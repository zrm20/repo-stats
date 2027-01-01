using System;
using System.Collections;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using Photon.Pun;
using UnityEngine;
using UnityEngine.InputSystem;

[BepInPlugin(Id, "Duck Multiplier", "0.2.0")]
public sealed class DuckMultiplierPlugin : BaseUnityPlugin
{
    private const string Id = "repo.othermods.duckmultiplier";
    private static DuckMultiplierPlugin? plugin;
    private readonly DuckGroups<ItemRubberDuck> groups = new();
    private LevelGenerator? level;
    private ConfigEntry<int> maxDucks = null!;
    private bool debugKeys;
    private Harmony? harmony;
    private AccessTools.FieldRef<ItemEquippable, bool> equipped = null!;
    private AccessTools.FieldRef<ItemEquippable, float> equipTimer = null!;
    private AccessTools.FieldRef<ItemAttributes, string> instanceName = null!;

    private void Awake()
    {
        debugKeys = Config.Bind("Debug", "EnableDebugHotkeys", false,
            "Solo and host testing only. F9 spawns a charged duck, F10 launches one. Restart to change.").Value;
        maxDucks = Config.Bind("Gameplay", "MaxDucks", DuckGroups<ItemRubberDuck>.DefaultLimit,
            new ConfigDescription("Maximum live ducks per original, including the original. Set to 1 to disable multiplication.",
                new AcceptableValueRange<int>(1, int.MaxValue)));
        try
        {
            equipped = AccessTools.FieldRefAccess<ItemEquippable, bool>("isEquipped");
            equipTimer = AccessTools.FieldRefAccess<ItemEquippable, float>("wasEquippedTimer");
            instanceName = AccessTools.FieldRefAccess<ItemAttributes, string>("instanceName");
            harmony = new Harmony(Id);
            harmony.Patch(AccessTools.Method(typeof(ItemRubberDuck), nameof(ItemRubberDuck.Quack), Type.EmptyTypes),
                prefix: new HarmonyMethod(typeof(DuckMultiplierPlugin), nameof(BeforeQuack)),
                postfix: new HarmonyMethod(typeof(DuckMultiplierPlugin), nameof(AfterQuack)));
            plugin = this;
            Logger.LogInfo($"Patched ItemRubberDuck.Quack. MaxDucks={maxDucks.Value}");
            if (debugKeys)
                Logger.LogInfo("Debug keys enabled. F9 spawns a charged duck, F10 launches one.");
        }
        catch (Exception error)
        {
            Logger.LogError($"Duck multiplication disabled: {error}");
        }
    }

    private void OnDestroy()
    {
        plugin = null;
        harmony?.UnpatchSelf();
    }

    private void Update()
    {
        RefreshLevel();
        if (!debugKeys || plugin != this || Keyboard.current is not { } keys)
            return;

        bool launch = keys.f10Key.wasPressedThisFrame;
        if (!launch && !keys.f9Key.wasPressedThisFrame)
            return;

        try
        {
            if (CanSpawn())
                SpawnTestDuck(launch);
        }
        catch (Exception error)
        {
            Logger.LogWarning($"Debug duck spawn failed: {error}");
        }
    }

    private void SpawnTestDuck(bool launch)
    {
        var player = PlayerAvatar.instance;
        var controller = PlayerController.instance;
        if (!player || !controller || !CameraAim.Instance || !StatsManager.instance)
        {
            Logger.LogWarning("Debug spawn needs a local player, aim camera and item dictionary.");
            return;
        }

        var view = CameraAim.Instance.transform;
        var direction = launch ? view.forward : Vector3.ProjectOnPlane(view.forward, Vector3.up).normalized;
        if (direction.sqrMagnitude < 0.5f)
            direction = player.transform.forward;

        const float distance = 1.5f;
        const float radius = 0.3f;
        var position = view.position + direction * distance;
        bool Blocks(Collider collider) => collider && !collider.transform.IsChildOf(player.transform) &&
            !collider.transform.IsChildOf(controller.transform);
        if (Physics.SphereCastAll(view.position, radius, direction, distance, ~0, QueryTriggerInteraction.Ignore)
                .Any(hit => Blocks(hit.collider)) ||
            Physics.OverlapSphere(position, radius, ~0, QueryTriggerInteraction.Ignore).Any(Blocks))
        {
            Logger.LogWarning("Debug spawn blocked. Aim into open space.");
            return;
        }

        foreach (var item in StatsManager.instance.itemDictionary.Values)
        {
            if (!item || item.prefab?.Prefab is not { } asset || !asset || !asset.GetComponent<ItemRubberDuck>())
                continue;

            SpawnDuck(item.prefab, position, Quaternion.LookRotation(direction), launch ? direction * 15f : null,
                100, null);
            return;
        }
        Logger.LogWarning("Debug spawn could not find the rubber duck in the item dictionary.");
    }

    private void RefreshLevel()
    {
        if (level == LevelGenerator.Instance)
            return;

        groups.Reset();
        level = LevelGenerator.Instance;
    }

    private static bool CanSpawn()
    {
        return SemiFunc.IsMasterClientOrSingleplayer() && LevelGenerator.Instance &&
            SemiFunc.RunIsLevel() && SemiFunc.LevelGenDone();
    }

    // Quack spends charge even on the last valid bounce. Capture eligibility first.
    private static void BeforeQuack(ItemRubberDuck __instance, out bool __state)
    {
        __state = false;
        if (plugin == null || plugin.maxDucks.Value <= 1 || !CanSpawn())
            return;

        var battery = __instance.GetComponent<ItemBattery>();
        var grab = __instance.GetComponent<PhysGrabObject>();
        var item = __instance.GetComponent<ItemEquippable>();
        __state = battery && battery.batteryLife > 0 && grab && !grab.grabbed &&
            item && !plugin.equipped(item) && plugin.equipTimer(item) <= 0;
    }

    private static void AfterQuack(ItemRubberDuck __instance, bool __state)
    {
        if (!__state || plugin == null || !__instance)
            return;

        try
        {
            plugin.Multiply(__instance);
        }
        catch (Exception error)
        {
            plugin.Logger.LogWarning($"Duck spawn failed: {error}");
        }
    }

    private void Multiply(ItemRubberDuck source)
    {
        var attributes = source.GetComponent<ItemAttributes>();
        var grab = source.GetComponent<PhysGrabObject>();
        if (!attributes || !attributes.item || attributes.item.prefab == null || !grab || !grab.rb)
            return;

        // The first impact can arrive before this frame's Update.
        RefreshLevel();
        if (!TryPlacement(grab, out var position, out var velocity))
            return;

        int charge = Mathf.FloorToInt(source.GetComponent<ItemBattery>().batteryLife);
        if (!groups.TryReserve(source, maxDucks.Value, duck => !duck, out var group))
            return;

        SpawnDuck(attributes.item.prefab, position, grab.rb.rotation, velocity, charge, group);
    }

    private void SpawnDuck(PrefabRef prefab, Vector3 position, Quaternion rotation, Vector3? velocity,
        int charge, DuckGroups<ItemRubberDuck>.Group? group)
    {
        bool multiplayer = SemiFunc.IsMultiplayer();
        GameObject? spawned = null;
        bool registered = false;
        try
        {
            spawned = multiplayer
                ? PhotonNetwork.InstantiateRoomObject(prefab.ResourcePath, position, rotation)
                : Instantiate(prefab.Prefab, position, rotation);
            if (!spawned)
                return;

            var copy = spawned.GetComponent<ItemRubberDuck>();
            if (!copy || !copy.GetComponent<ItemBattery>() || !copy.GetComponent<PhysGrabObject>()?.rb ||
                !copy.GetComponent<ItemAttributes>())
                throw new InvalidOperationException("The duck prefab is missing required components.");

            if (group != null)
                groups.Register(copy, group);
            registered = true;
            if (debugKeys && group != null)
                Logger.LogInfo($"Duck multiplied. Group size={group.Count}/{maxDucks.Value}.");
            StartCoroutine(Launch(copy, velocity, charge, level!));
        }
        finally
        {
            if (!registered)
            {
                if (group != null)
                    groups.Cancel(group);
                if (spawned && multiplayer)
                    PhotonNetwork.Destroy(spawned);
                else if (spawned)
                    Destroy(spawned);
            }
        }
    }

    private static bool TryPlacement(PhysGrabObject source, out Vector3 position, out Vector3 velocity)
    {
        var body = source.rb;
        var outgoing = body.linearVelocity;
        var forward = outgoing.sqrMagnitude > 0.01f ? outgoing.normalized : Vector3.up;
        var side = Vector3.Cross(Vector3.up, forward);
        side = side.sqrMagnitude > 0.01f ? side.normalized : Vector3.right;
        float radius = Mathf.Max(0.12f, source.boundingBox.magnitude * 0.5f);
        float distance = 2 * radius + 0.05f;
        var origin = body.position;
        foreach (var direction in new[] { forward + side, forward - side, forward, side, -side, Vector3.up })
        {
            var normal = direction.normalized;
            var candidate = origin + normal * distance;
            if (Physics.CheckSphere(candidate, radius, ~0, QueryTriggerInteraction.Ignore))
                continue;

            // Keep the copy on the same side of thin walls as the original.
            if (Physics.RaycastAll(origin, normal, distance, ~0, QueryTriggerInteraction.Ignore)
                .Any(hit => hit.rigidbody != body))
                continue;

            position = candidate;
            velocity = normal * Mathf.Clamp(outgoing.magnitude, 6f, 20f);
            return true;
        }

        position = velocity = Vector3.zero;
        return false;
    }

    private IEnumerator Launch(ItemRubberDuck copy, Vector3? velocity, int charge, LevelGenerator spawnLevel)
    {
        var attributes = copy.GetComponent<ItemAttributes>();
        var grab = copy.GetComponent<PhysGrabObject>();
        var battery = copy.GetComponent<ItemBattery>();
        // SetItemNameLOGIC restores the saved battery. EnableRigidbody runs separately.
        float deadline = Time.time + 2f;
        while (copy && grab && grab.rb && battery && attributes && spawnLevel &&
            spawnLevel == LevelGenerator.Instance && CanSpawn())
        {
            if (grab.grabbed)
                yield break;

            if (!grab.rb.isKinematic && !string.IsNullOrEmpty(instanceName(attributes)))
            {
                battery.SetBatteryLife(charge);
                if (velocity.HasValue)
                    grab.rb.linearVelocity = velocity.Value;
                if (debugKeys)
                    Logger.LogInfo($"Duck ready. Battery={battery.batteryLife}%, launched={velocity.HasValue}.");
                yield break;
            }

            if (Time.time >= deadline)
            {
                Logger.LogWarning("Duck initialization timed out before launch.");
                yield break;
            }
            yield return null;
        }
    }
}
