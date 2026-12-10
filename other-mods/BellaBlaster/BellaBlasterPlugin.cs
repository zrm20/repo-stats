using System;
using System.Collections;
using BepInEx;
using HarmonyLib;
using Photon.Pun;
using UnityEngine;

[BepInPlugin(Id, "Bella Blaster", "0.1.0")]
public sealed class BellaBlasterPlugin : BaseUnityPlugin
{
    private const string Id = "repo.othermods.bellablaster";
    private const string SpawnMarker = Id + ".spawn";
    private const string BellaPrefabName = "Enemy - Tricycle";
    private const float MuzzleOffset = 0.7f;
    private const float LaunchSpeed = 3f;
    private static readonly AccessTools.FieldRef<EnemyParent, bool> SetupDone =
        AccessTools.FieldRefAccess<EnemyParent, bool>("SetupDone");
    private static readonly AccessTools.FieldRef<EnemyParent, bool> FirstSpawnPointUsed =
        AccessTools.FieldRefAccess<EnemyParent, bool>("firstSpawnPointUsed");
    private static readonly Action<EnemyParent> SpawnEnemy =
        AccessTools.MethodDelegate<Action<EnemyParent>>(AccessTools.Method(typeof(EnemyParent), "Spawn"));
    private static readonly AccessTools.FieldRef<EnemyTricycle, Rigidbody> TricycleBody =
        AccessTools.FieldRefAccess<EnemyTricycle, Rigidbody>("rb");
    private readonly System.Random random = new();
    private static BellaBlasterPlugin? plugin;
    private PrefabRef? bella;
    private Harmony? harmony;

    private void Awake()
    {
        plugin = this;
        harmony = new Harmony(Id);
        harmony.PatchAll(typeof(BellaBlasterPlugin).Assembly);
    }

    private void OnDestroy()
    {
        harmony?.UnpatchSelf();
        plugin = null;
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(ItemGunLaser), "OnStateShootStart")]
    private static void AfterBeamStarts(Transform ___muzzleTransform)
    {
        if (plugin is not { } current || !___muzzleTransform || !SemiFunc.IsMasterClientOrSingleplayer() ||
            !SemiFunc.LevelGenDone() || !SemiFunc.RunIsLevel() || current.random.Next(10) != 0)
            return;

        try
        {
            current.LaunchFrom(___muzzleTransform);
        }
        catch (Exception exception)
        {
            current.Logger.LogError(exception);
        }
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(EnemyParent), "Update")]
    private static void CompleteNetworkSetup(EnemyParent __instance)
    {
        if (!SetupDone(__instance) && PhotonNetwork.InRoom &&
            __instance.photonView?.InstantiationData is [SpawnMarker])
            Initialize(__instance);
    }

    private static void Initialize(EnemyParent enemy)
    {
        FirstSpawnPointUsed(enemy) = true;
        SetupDone(enemy) = true;
    }

    private void LaunchFrom(Transform muzzle)
    {
        Vector3 direction = muzzle.forward;
        Vector3 position = muzzle.position + direction * MuzzleOffset;
        int obstruction = SemiFunc.LayerMaskGetVisionObstruct();
        if (Physics.SphereCast(muzzle.position, 0.2f, direction, out _, MuzzleOffset, obstruction, QueryTriggerInteraction.Ignore) ||
            Physics.CheckSphere(position, 0.2f, obstruction, QueryTriggerInteraction.Ignore))
            return;

        bella ??= FindBella();
        if (bella == null || !bella.Prefab)
        {
            Logger.LogWarning("Could not find Bella in the game's enemy prefabs.");
            return;
        }

        Vector3 heading = Vector3.ProjectOnPlane(direction, Vector3.up);
        Quaternion rotation = heading.sqrMagnitude > 0.001f ? Quaternion.LookRotation(heading) : Quaternion.identity;
        GameObject spawned = PhotonNetwork.InRoom
            ? PhotonNetwork.InstantiateRoomObject(bella.ResourcePath, position, rotation, 0, new object[] { SpawnMarker })
            : Instantiate(bella.Prefab, position, rotation);
        if (!spawned || !spawned.TryGetComponent(out EnemyParent enemy))
        {
            Logger.LogWarning("Bella's prefab did not produce an EnemyParent.");
            return;
        }

        Initialize(enemy);
        StartCoroutine(ActivateBella(enemy, direction));
    }

    private static PrefabRef? FindBella()
    {
        foreach (EnemySetup setup in EnemyDirector.instance.enemiesDifficulty1)
        {
            if (!setup)
                continue;

            foreach (PrefabRef prefab in setup.spawnObjects)
            {
                if (prefab?.Prefab is { } asset && asset &&
                    string.Equals(asset.name, BellaPrefabName, StringComparison.OrdinalIgnoreCase))
                    return prefab;
            }
        }

        return null;
    }

    private IEnumerator ActivateBella(EnemyParent enemy, Vector3 direction)
    {
        EnemyDirector director = EnemyDirector.instance;
        float deadline = Time.realtimeSinceStartup + 2f;
        while (enemy && director && !director.enemiesSpawned.Contains(enemy) && Time.realtimeSinceStartup < deadline)
            yield return null;

        if (!enemy || !director || !SemiFunc.IsMasterClientOrSingleplayer())
            yield break;

        if (!director.enemiesSpawned.Contains(enemy))
        {
            Logger.LogWarning("Bella did not finish attaching to the enemy director.");
            yield break;
        }

        SpawnEnemy(enemy);
        var tricycle = enemy.GetComponentInChildren<EnemyTricycle>();
        Rigidbody? body = tricycle ? TricycleBody(tricycle) : null;
        if (body && !body.isKinematic)
            body.AddForce(direction * LaunchSpeed, ForceMode.VelocityChange);

        Logger.LogInfo("Bella spawned from a Photon Blaster.");
    }
}
