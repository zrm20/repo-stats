using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using Photon.Pun;
using UnityEngine;
using UnityEngine.InputSystem;

[BepInPlugin(Id, "Bella Blaster", "0.3.0")]
public sealed class BellaBlasterPlugin : BaseUnityPlugin
{
    private const string Id = "repo.othermods.bellablaster";
    private const float MuzzleOffset = 0.7f;
    private const float LaunchSpeed = 0.6f;
    private Enemy? spawningBella;
    // Trace-only sessions must remain usable even if the enemy API changes.
    private static class EnemyBindings
    {
        internal static readonly AccessTools.FieldRef<EnemyParent, bool> SetupDone =
            AccessTools.FieldRefAccess<EnemyParent, bool>("SetupDone");
        internal static readonly AccessTools.FieldRef<EnemyParent, bool> FirstSpawnPointUsed =
            AccessTools.FieldRefAccess<EnemyParent, bool>("firstSpawnPointUsed");
        internal static readonly Action<EnemyParent> SpawnEnemy =
            AccessTools.MethodDelegate<Action<EnemyParent>>(AccessTools.Method(typeof(EnemyParent), "Spawn"));
        internal static readonly AccessTools.FieldRef<EnemyTricycle, Rigidbody> TricycleBody =
            AccessTools.FieldRefAccess<EnemyTricycle, Rigidbody>("rb");
    }
    private readonly System.Random random = new();
    private static BellaBlasterPlugin? plugin;
    private PrefabRef? bella;
    private Harmony? harmony;
    private ConfigEntry<int> spawnChance = null!;
    private bool debugKeys;
    private bool observe;
    private bool suppress;
    private readonly ConditionalWeakTable<ItemGun, object> decidedCharges = new();
    private static readonly object SpentCharge = new();
    private AccessTools.FieldRef<ItemBattery, int> batteryBars = null!;
    private int? chanceOverride;
    private int Chance => chanceOverride ?? spawnChance.Value;

    private void Awake()
    {
        spawnChance = Config.Bind("Gameplay", "BellaChancePercent", BellaRoll.DefaultChance,
            new ConfigDescription("Chance for Bella to replace a Photon Blaster shot.", new AcceptableValueRange<int>(0, 100)));
        debugKeys = Config.Bind("Debug", "EnableDebugHotkeys", false,
            "Host testing in levels only. F6 blaster, F7 Bella, F8 toggle chance. Restart to change.").Value;
        observe = Config.Bind("Debug", "ObserveOnly", false,
            "Trace host firing requests without changing gameplay. Restart to change modes.").Value;
        suppress = Config.Bind("Debug", "SuppressOnly", false,
            "Suppress every charged blaster shot and spend one bar without spawning Bella. ObserveOnly takes priority. Restart to change modes.").Value;
        if (observe && suppress)
        {
            Logger.LogWarning("ObserveOnly takes priority over SuppressOnly. Shots remain normal.");
            suppress = false;
        }
        string prefixName = observe ? nameof(ObserveShot) : nameof(HandleShot);
        string mode = observe ? "ObserveOnly" : suppress ? "SuppressOnly" : "Replacement";
        Logger.LogInfo($"Bella Blaster {Info.Metadata.Version} mode={mode} configuredChance={spawnChance.Value}%");
        try
        {
            if (!observe)
                batteryBars = AccessTools.FieldRefAccess<ItemBattery, int>("batteryLifeInt");
            if (!observe && !suppress)
                System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(EnemyBindings).TypeHandle);
            var target = AccessTools.Method(typeof(ItemGun), "StateSet", new[] { typeof(ItemGun.State) })
                ?? throw new MissingMethodException("ItemGun.StateSet(ItemGun.State)");
            var prefix = AccessTools.Method(typeof(BellaBlasterPlugin), prefixName);
            plugin = this;
            harmony = new Harmony(Id);
            harmony.Patch(target, prefix: new HarmonyMethod(prefix),
                postfix: !observe ? new HarmonyMethod(typeof(BellaBlasterPlugin), nameof(TraceSuppression)) : null);
            if (Harmony.GetPatchInfo(target)?.Prefixes.Any(p => p.owner == Id && p.PatchMethod == prefix) != true)
                throw new InvalidOperationException("Prefix missing from Harmony patch list.");
            Logger.LogInfo($"Verified ItemGun.StateSet prefix={prefixName} owner={Id}");
            if (!suppress && (!observe || debugKeys))
            {
                var spawn = AccessTools.Method(typeof(SemiFunc), "EnemySpawn", new[] { typeof(Enemy) });
                harmony.Patch(spawn, prefix: new HarmonyMethod(typeof(BellaBlasterPlugin), nameof(KeepDropPosition)));
            }
            if (debugKeys)
                Logger.LogInfo(suppress ? "SuppressOnly forces 100% suppression. F6 blaster enabled, F7 and F8 disabled."
                    : "Debug keys enabled. F6 blaster, F7 Bella, F8 toggle chance.");
        }
        catch (Exception exception)
        {
            plugin = null;
            Logger.LogError($"Failed to install Bella Blaster hooks: {exception}");
        }
    }

    private void Update()
    {
        if (!debugKeys || plugin != this || Keyboard.current is not { } keys)
            return;
        bool gun = keys.f6Key.wasPressedThisFrame;
        bool enemy = !suppress && keys.f7Key.wasPressedThisFrame;
        bool toggle = !suppress && keys.f8Key.wasPressedThisFrame;
        if (!gun && !enemy && !toggle)
            return;

        try
        {
            if (!RunManager.instance || !LevelGenerator.Instance || !SemiFunc.RunIsLevel() ||
                !SemiFunc.LevelGenDone() || !SemiFunc.IsMasterClientOrSingleplayer())
                return;
            if (toggle)
            {
                if (observe)
                    Logger.LogInfo("F8 ignored in ObserveOnly mode. Disable ObserveOnly and restart to replace shots.");
                else
                {
                    chanceOverride = Chance == 100 ? BellaRoll.DefaultChance : 100;
                    Logger.LogInfo($"Session replacement chance = {Chance}%.");
                }
            }
            if (!gun && !enemy)
                return;
            var player = PlayerAvatar.instance;
            var controller = PlayerController.instance;
            if (!player || !controller || !CameraAim.Instance)
            {
                Logger.LogWarning("Debug spawn needs an active local player and aim camera.");
                return;
            }
            Transform view = CameraAim.Instance.transform;
            Vector3 forward = Vector3.ProjectOnPlane(view.forward, Vector3.up).normalized;
            if (forward.sqrMagnitude < 0.5f)
                forward = player.transform.forward;
            string key = gun ? "F6" : "F7";
            float distance = gun ? 1.5f : 2.5f;
            float radius = gun ? 0.18f : 0.35f;
            int mask = SemiFunc.LayerMaskGetVisionObstruct();
            // The local controller and avatar can live in separate hierarchies.
            bool Blocks(Collider c) => c && !c.transform.IsChildOf(player.transform)
                && !c.transform.IsChildOf(controller.transform);
            var obstacle = Physics.SphereCastAll(view.position, radius, forward, distance, mask, QueryTriggerInteraction.Ignore)
                .Where(hit => Blocks(hit.collider)).OrderBy(hit => hit.distance).FirstOrDefault();
            if (obstacle.collider)
                distance = obstacle.distance - 0.05f;
            Vector3 position = view.position + forward * distance;
            var blocked = distance < (gun ? 0.65f : 1f) ? obstacle.collider :
                Physics.OverlapSphere(position, radius, mask, QueryTriggerInteraction.Ignore).FirstOrDefault(Blocks);
            if (blocked)
            {
                Logger.LogWarning($"{key} blocked by {blocked.name} root={blocked.transform.root.name} " +
                    $"layer={LayerMask.LayerToName(blocked.gameObject.layer)} origin={view.position} distance={distance:F2}");
                return;
            }
            Logger.LogInfo($"{key} spawn requested at {position} from {view.position}.");
            if (gun)
                SpawnBlaster(position, Quaternion.LookRotation(forward));
            else
            {
                System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(EnemyBindings).TypeHandle);
                SpawnBella(position, Vector3.zero);
            }
        }
        catch (Exception exception)
        {
            Logger.LogError($"Debug hotkey failed: {exception}");
        }
    }

    private void SpawnBlaster(Vector3 position, Quaternion rotation)
    {
        foreach (var item in StatsManager.instance.itemDictionary.Values)
        {
            if (!item || item.prefab?.Prefab is not { } asset || !asset ||
                !asset.GetComponent<ItemGunLaser>() || !asset.GetComponent<ItemGun>() ||
                !asset.GetComponent<ItemBattery>() || !asset.GetComponent<ItemAttributes>())
                continue;

            var spawned = PhotonNetwork.InRoom
                ? PhotonNetwork.InstantiateRoomObject(item.prefab.ResourcePath, position, rotation)
                : Instantiate(asset, position, rotation);
            if (!spawned)
                throw new InvalidOperationException($"Could not instantiate {item.prefab.ResourcePath}");
            Logger.LogInfo($"F6 spawned {asset.name} at {position}. Waiting for item registration.");
            StartCoroutine(FillBlaster(spawned.GetComponent<ItemBattery>(), spawned.GetComponent<ItemAttributes>()));
            return;
        }
        Logger.LogWarning("F6 could not find a battery-powered ItemGunLaser in the item dictionary.");
    }

    private IEnumerator FillBlaster(ItemBattery battery, ItemAttributes attributes)
    {
        var instanceName = AccessTools.Field(typeof(ItemAttributes), "instanceName");
        float deadline = Time.realtimeSinceStartup + 5f;
        do
        {
            yield return null;
            if (!battery || !attributes || !SemiFunc.IsMasterClientOrSingleplayer())
                yield break;
            if (!string.IsNullOrEmpty(instanceName?.GetValue(attributes) as string))
            {
                battery.SetBatteryLife(100);
                Logger.LogInfo($"F6 charged blaster {SessionId(battery)} to 100%.");
                yield break;
            }
        } while (Time.realtimeSinceStartup < deadline);
        Logger.LogWarning("F6 blaster registration timed out. Full charge unconfirmed.");
    }

    private void OnDestroy()
    {
        harmony?.UnpatchSelf();
        plugin = null;
    }

    private static void ObserveShot(ItemGun __instance, ItemGun.State __0, ItemGun.State ___stateCurrent,
        ItemBattery ___itemBattery)
    {
        if (plugin is not { } current || __0 != ItemGun.State.Shooting || ___stateCurrent == __0)
            return;

        try
        {
            if (!SemiFunc.IsMasterClientOrSingleplayer())
                return;

            bool laser = __instance.TryGetComponent(out ItemGunLaser beam);
            string muzzle = laser && beam.muzzleTransform ? beam.muzzleTransform.position.ToString("F2") : "unknown";
            object? bars = ___itemBattery ? AccessTools.Field(typeof(ItemBattery), "batteryLifeInt")?.GetValue(___itemBattery) : null;
            // Stock laser damage attribution uses the last grabber, not the gun's network owner.
            var holder = __instance.TryGetComponent(out PhysGrabObject grab)
                ? AccessTools.Field(typeof(PhysGrabObject), "lastPlayerGrabbing")?.GetValue(grab) as PlayerAvatar
                : null;
            bool qualifies = laser && ___stateCurrent == ItemGun.State.Buildup && bars is int count && count > 0
                && SemiFunc.RunIsLevel() && SemiFunc.LevelGenDone();
            current.Logger.LogInfo($"ShotRequest host=True gun={SessionId(__instance)} from={___stateCurrent} requested={__0} " +
                $"laser={laser} battery={bars ?? "unknown"} muzzle={muzzle} lastGrabber={SessionId(holder)} qualifies={qualifies}");
        }
        catch (Exception exception)
        {
            current.Logger.LogError($"Shot observation failed: {exception}");
        }
    }

    private static string SessionId(Component? item)
    {
        if (item == null)
            return "unknown";
        return item.TryGetComponent(out PhotonView view) && view.ViewID > 0
            ? $"view-{view.ViewID}" : $"local-{item.GetInstanceID()}";
    }

    private static bool HandleShot(ItemGun __instance, ref ItemGun.State __0, ItemGun.State ___stateCurrent,
        ItemBattery ___itemBattery, out int __state)
    {
        __state = 0;
        if (plugin is not { } current || !SemiFunc.IsMasterClientOrSingleplayer())
            return true;

        // Rearm only on a new charge. Repeated Shooting requests must neither
        // spend another bar nor restart the cooldown, even on the final bar.
        if (__0 == ItemGun.State.Buildup && ___stateCurrent != ItemGun.State.Buildup)
            current.decidedCharges.Remove(__instance);
        if (__0 != ItemGun.State.Shooting || !__instance.TryGetComponent(out ItemGunLaser laser) ||
            !SemiFunc.RunIsLevel() || !SemiFunc.LevelGenDone())
            return true;
        if (current.decidedCharges.TryGetValue(__instance, out _))
            return false;
        if (___stateCurrent != ItemGun.State.Buildup || !___itemBattery)
            return true;
        int before = current.batteryBars(___itemBattery);
        if (before <= 0)
            return true;

        current.decidedCharges.Add(__instance, SpentCharge);
        if (!current.suppress && !BellaRoll.Hits(current.random, current.Chance))
            return true;

        __state = before;
        __0 = ItemGun.State.Reloading;
        ___itemBattery.RemoveFullBar(1);
        if (!current.suppress)
        {
            try
            {
                current.QueueDrop(__instance, laser);
            }
            catch (Exception exception)
            {
                current.Logger.LogError($"Bella drop failed after suppression: {exception}");
            }
        }
        return true;
    }

    private static void TraceSuppression(ItemGun __instance, ItemGun.State ___stateCurrent,
        ItemBattery ___itemBattery, int __state)
    {
        if (__state <= 0 || plugin is not { } current)
            return;
        int after = current.batteryBars(___itemBattery);
        bool expected = after == __state - 1 && ___stateCurrent == ItemGun.State.Reloading;
        if (expected && !current.debugKeys && !current.suppress)
            return;
        string message = $"SuppressedShot gun={SessionId(__instance)} from=Buildup requested=Shooting " +
            $"after={___stateCurrent} batteryBefore={__state} batteryAfter={after}";
        if (expected)
            current.Logger.LogInfo(message);
        else
            current.Logger.LogWarning(message);
    }

    private void QueueDrop(ItemGun gun, ItemGunLaser laser)
    {
        var muzzle = laser.muzzleTransform ? laser.muzzleTransform : gun.transform;
        var grab = gun.GetComponent<PhysGrabObject>();
        var holder = grab ? grab.playerGrabbing?.FirstOrDefault(g => g && g.playerAvatar)?.playerAvatar : null;
        // Snapshot the firing player, never the host camera for a remote gun.
        Vector3 origin = holder && holder.localCamera ? holder.localCamera.transform.position :
            holder ? holder.transform.position + Vector3.up : gun.transform.position;
        Vector3 preferred = muzzle.position + muzzle.forward * MuzzleOffset;
        var candidates = new List<Vector3> { preferred, muzzle.position, gun.transform.position };
        // Search rings around the muzzle and around the holder's feet. Lift low
        // samples so a floor-facing gun can still release Bella above the floor.
        foreach (var center in new[] { muzzle.position, origin })
        {
            for (int ring = 1; ring <= 2; ring++)
            for (int i = 0; i < 8; i++)
            {
                var offset = Quaternion.Euler(0, i * 45f, 0) * Vector3.forward * (ring * 0.75f);
                var sample = center + offset;
                sample.y = Mathf.Max(sample.y, origin.y - 0.55f);
                candidates.Add(sample);
                // A low ceiling or shelf may block head-height points near the holder.
                if (center == origin && ring == 1)
                    candidates.Add(sample - Vector3.up * 0.65f);
            }
        }
        var ordered = candidates.OrderBy(p => (p - preferred).sqrMagnitude).ToArray();
        if (debugKeys)
            Logger.LogInfo($"Bella placement gun={SessionId(gun)} holder={SessionId(holder)} preferred={preferred} origin={origin}");
        StartCoroutine(DropWhenClear(EnemyDirector.instance, gun.transform, origin, muzzle.forward, ordered));
    }

    private static bool SameLevel(EnemyDirector director) =>
        director && director == EnemyDirector.instance && LevelGenerator.Instance && RunManager.instance &&
        SemiFunc.RunIsLevel() && SemiFunc.LevelGenDone() && SemiFunc.IsMasterClientOrSingleplayer();

    private IEnumerator DropWhenClear(EnemyDirector director, Transform gun, Vector3 origin,
        Vector3 direction, Vector3[] candidates)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            if (!SameLevel(director))
                yield break;
            for (int i = 0; i < candidates.Length; i++)
            {
                Vector3 point = candidates[i];
                if (!ClearDrop(origin, point, gun))
                    continue;

                if (debugKeys)
                    Logger.LogInfo($"Bella placement target={point} fallback={i != 0} attempt={attempt + 1}");
                // No forward kick on fallback points near walls or the shooter.
                SpawnBella(point, i == 0 ? direction : Vector3.zero);
                yield break;
            }
            if (attempt < 4)
                yield return new WaitForSecondsRealtime(0.15f);
        }
        Logger.LogError($"Bella drop failed: no clear supported position near {candidates[0]} after five checks.");
    }

    private static bool ClearDrop(Vector3 origin, Vector3 point, Transform gun)
    {
        const float radius = 0.35f;
        const QueryTriggerInteraction triggers = QueryTriggerInteraction.Ignore;
        int mask = SemiFunc.LayerMaskGetVisionObstruct();
        int geometry = mask & ~LayerMask.GetMask("Player");
        // Trace from the holder, since a clipped muzzle may already be beyond a wall.
        Vector3 path = point - origin;
        if (Physics.RaycastAll(origin, path.normalized, path.magnitude, geometry, triggers)
            .Any(hit => !gun || !hit.collider.transform.IsChildOf(gun)))
            return false;
        if (!Physics.Raycast(point, Vector3.down, out var floor, 4f, geometry, triggers) ||
            floor.normal.y < 0.6f || floor.distance < radius + 0.05f ||
            (gun && floor.collider.transform.IsChildOf(gun)))
            return false;

        // Check the whole fall, including players and the gun at the destination.
        Vector3 bottom = floor.point + Vector3.up * (radius + 0.05f);
        return !Physics.CheckCapsule(bottom, point + Vector3.up * 0.3f, radius, mask, triggers);
    }

    private void SpawnBella(Vector3 position, Vector3 direction)
    {
        if (bella == null || !bella.Prefab)
            bella = FindBella();
        if (bella == null || !bella.Prefab)
        {
            Logger.LogError("Bella drop failed: missing enemy prefab.");
            return;
        }

        Vector3 heading = Vector3.ProjectOnPlane(direction, Vector3.up);
        Quaternion rotation = heading.sqrMagnitude > 0.001f ? Quaternion.LookRotation(heading) : Quaternion.identity;
        GameObject spawned = PhotonNetwork.InRoom
            ? PhotonNetwork.InstantiateRoomObject(bella.ResourcePath, position, rotation)
            : Instantiate(bella.Prefab, position, rotation);
        if (!spawned)
        {
            Logger.LogError("Bella drop failed: prefab instantiation failed.");
            return;
        }

        StartCoroutine(ActivateBella(spawned, position, direction));
    }


    private static PrefabRef? FindBella()
    {
        var director = EnemyDirector.instance;
        foreach (EnemySetup setup in director.enemiesDifficulty1.Concat(director.enemiesDifficulty2).Concat(director.enemiesDifficulty3))
        {
            if (!setup)
                continue;

            foreach (PrefabRef prefab in setup.spawnObjects)
            {
                if (prefab?.Prefab is { } asset && asset &&
                    asset.GetComponent<EnemyParent>() && asset.GetComponentInChildren<EnemyTricycle>(true))
                    return prefab;
            }
        }

        return null;
    }

    // OnSpawn normally asks the director for a distant level point. Only bypass
    // that choice during our own initial SpawnRPC. Later respawns stay vanilla.
    private static bool KeepDropPosition(Enemy __0, ref bool __result)
    {
        if (!__0 || plugin is not { } current || current.spawningBella != __0)
            return true;
        current.spawningBella = null;
        __result = true;
        return false;
    }

    private IEnumerator ActivateBella(GameObject spawned, Vector3 position, Vector3 direction)
    {
        EnemyDirector director = EnemyDirector.instance;
        bool released = false;
        Rigidbody? body;
        var enemy = spawned.GetComponent<EnemyParent>();
        try
        {
            if (!enemy || !SameLevel(director))
                yield break;
            // EnemyParent's stock Photon serialization carries SetupDone to other clients.
            EnemyBindings.FirstSpawnPointUsed(enemy) = true;
            EnemyBindings.SetupDone(enemy) = true;
            float deadline = Time.realtimeSinceStartup + 2f;
            while (enemy && SameLevel(director) && !director.enemiesSpawned.Contains(enemy) &&
                   Time.realtimeSinceStartup < deadline)
                yield return null;

            if (!enemy || !SameLevel(director) || !director.enemiesSpawned.Contains(enemy))
                yield break;

            var actor = enemy.GetComponentInChildren<Enemy>(true);
            actor.EnemyTeleported(position);
            spawningBella = actor;
            try
            {
                EnemyBindings.SpawnEnemy(enemy);
                if (spawningBella)
                {
                    Logger.LogError("Bella placement hook was not reached during Spawn.");
                    yield break;
                }
            }
            finally
            {
                spawningBella = null;
            }
            var tricycle = enemy.GetComponentInChildren<EnemyTricycle>(true);
            body = tricycle ? EnemyBindings.TricycleBody(tricycle) : null;
            var physics = enemy.GetComponentInChildren<EnemyRigidbody>(true);
            if (!body || !physics || !body.TryGetComponent(out PhysGrabObject grab))
            {
                Logger.LogWarning("Bella activated without a usable physics body.");
                yield break;
            }
            // Let the stock spawn animation make Bella visible before releasing her.
            yield return new WaitForSeconds(0.65f);
            if (!body || !grab || !physics || !SameLevel(director))
                yield break;
            const float fallTime = 0.8f;
            physics.WarpDisable(fallTime);
            physics.DisableFollowPosition(fallTime, 1f);
            physics.DisableNoGravity(fallTime);
            grab.Teleport(position, body.rotation);
            if (!body.isKinematic)
                body.linearVelocity = direction * LaunchSpeed;
            released = true;
        }
        finally
        {
            if (!released && spawned && SemiFunc.IsMasterClientOrSingleplayer())
            {
                Logger.LogError($"Bella drop failed before release at {position}. Removing partial spawn.");
                if (enemy && director)
                    director.enemiesSpawned.Remove(enemy);
                if (PhotonNetwork.InRoom)
                    PhotonNetwork.Destroy(spawned);
                else
                    Destroy(spawned);
            }
        }
        if (!debugKeys)
            yield break;
        Logger.LogInfo($"Bella drop target={position} body={body.position} kinematic={body.isKinematic}");
        yield return new WaitForSeconds(0.6f);
        if (body)
            Logger.LogInfo($"Bella body after 0.6s={body.position} target={position}");
    }
}
