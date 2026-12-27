using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using Photon.Pun;
using UnityEngine;
using UnityEngine.InputSystem;

namespace LovePotion;

[BepInPlugin(Id, "Love Potion", "1.0.0")]
public sealed class LovePotionPlugin : BaseUnityPlugin
{
    private const string Id = "repo-stats.LovePotion";
    private const string PotionPath = "Valuables/02 Small/Valuable Wizard Love Potion";
    private Harmony? harmony;
    private bool debugKeys;

    private void Awake()
    {
        debugKeys = Config.Bind("Debug", "EnableDebugHotkeys", false,
            "F11 spawns a test potion in a generated level for solo players and hosts. Restart to change.").Value;
        if (debugKeys)
            Logger.LogInfo("Debug keys enabled. F11 spawns a love potion in front of the camera.");

        var source = Config.Bind("LovePotion", "PhraseSource", PhraseSource.Both,
            "GameOnly uses the game, UserOnly uses phrases.json, Both gives each source equal odds. Restart to reload.").Value;
        if (source == PhraseSource.GameOnly)
            return;

        var engine = new PhraseEngine(Paths.ConfigPath, source);
        if (source == PhraseSource.UserOnly && engine.LoadDiagnostic != null)
            Logger.LogWarning(engine.LoadDiagnostic);

        try
        {
            harmony = new Harmony(Id);
            PotionPatches.Enable(harmony, engine);
            Logger.LogInfo($"Patched both love potion generators. PhraseSource={source}");
        }
        catch (Exception error)
        {
            OnDestroy();
            Logger.LogError($"LovePotion disabled: {error}");
        }
    }

    private void OnDestroy()
    {
        harmony?.UnpatchSelf();
        harmony = null;
    }

    private void Update()
    {
        if (!debugKeys || Keyboard.current is not { } keys || !keys.f11Key.wasPressedThisFrame)
            return;

        try
        {
            SpawnTestPotion();
        }
        catch (Exception error)
        {
            Logger.LogError($"F11 potion spawn failed: {error}");
        }
    }

    private void SpawnTestPotion()
    {
        if (!LevelGenerator.Instance || !ValuableDirector.instance || !SemiFunc.RunIsLevel() ||
            !SemiFunc.LevelGenDone() || !SemiFunc.IsMasterClientOrSingleplayer() ||
            !PlayerAvatar.instance || !PlayerController.instance || !CameraAim.Instance)
        {
            Logger.LogWarning("F11 requires a solo player or host in a generated gameplay level.");
            return;
        }

        var view = CameraAim.Instance.transform;
        const float distance = 1.5f;
        var position = view.position + view.forward * distance;
        const float radius = 0.3f;
        bool Blocks(Collider collider) => collider &&
            !collider.transform.IsChildOf(PlayerAvatar.instance.transform) &&
            !collider.transform.IsChildOf(PlayerController.instance.transform);
        if (Array.Exists(Physics.SphereCastAll(view.position, radius, view.forward, distance, ~0,
                QueryTriggerInteraction.Ignore), hit => Blocks(hit.collider)) ||
            Array.Exists(Physics.OverlapSphere(position, radius, ~0, QueryTriggerInteraction.Ignore), Blocks))
        {
            Logger.LogWarning("F11 spawn blocked. Aim into open space.");
            return;
        }

        var prefab = Resources.Load<GameObject>(PotionPath);
        if (!prefab || !prefab.GetComponent<ValuableLovePotion>() || !prefab.GetComponent<ValuableObject>())
        {
            Logger.LogWarning($"F11 could not find the love potion prefab at {PotionPath}.");
            return;
        }

        var spawned = SemiFunc.IsMultiplayer()
            ? PhotonNetwork.InstantiateRoomObject(PotionPath, position, Quaternion.identity)
            : Instantiate(prefab, position, Quaternion.identity);
        if (!spawned)
            throw new InvalidOperationException("Could not instantiate the love potion.");
        spawned.GetComponent<ValuableObject>().DollarValueSetLogic();
        Logger.LogInfo($"F11 spawned a love potion at {position}.");
    }
}

internal static class PotionPatches
{
    private static PhraseEngine engine = null!;
    private static AccessTools.FieldRef<ValuableLovePotion, string> targetName = null!;
    private static AccessTools.FieldRef<PlayerAvatar, string> holderName = null!;

    [ThreadStatic]
    private static ValuableLovePotion? localizedPotion;

    internal static void Enable(Harmony harmony, PhraseEngine phrases)
    {
        var english = Generator("GenerateAffectionateSentence", Type.EmptyTypes);
        var localized = Generator("GenerateLocalizedAffectionateSentence",
            new[] { typeof(List<LocalizedAsset>), typeof(string).MakeByRefType() });
        targetName = AccessTools.FieldRefAccess<ValuableLovePotion, string>("playerName");
        holderName = AccessTools.FieldRefAccess<PlayerAvatar, string>("playerName");
        engine = phrases;

        harmony.Patch(english, prefix: new HarmonyMethod(typeof(PotionPatches), nameof(BeforeEnglish)));
        harmony.Patch(localized, prefix: new HarmonyMethod(typeof(PotionPatches), nameof(BeforeLocalized)),
            finalizer: new HarmonyMethod(typeof(PotionPatches), nameof(AfterLocalized)));
    }

    private static MethodInfo Generator(string name, Type[] parameters)
    {
        var method = AccessTools.DeclaredMethod(typeof(ValuableLovePotion), name, parameters);
        if (method == null || method.IsStatic || method.ReturnType != typeof(string))
            throw new MissingMethodException(nameof(ValuableLovePotion), name);
        return method;
    }

    private static bool BeforeEnglish(ValuableLovePotion __instance, ref string __result, bool __runOriginal)
    {
        return __runOriginal && (ReferenceEquals(localizedPotion, __instance) || Select(__instance, ref __result));
    }

    private static bool BeforeLocalized(ValuableLovePotion __instance, ref string __result,
        bool __runOriginal, out ValuableLovePotion? __state)
    {
        // A missing localized asset calls the English generator inside this invocation.
        __state = localizedPotion;
        bool runOriginal = __runOriginal && Select(__instance, ref __result);
        if (runOriginal)
            localizedPotion = __instance;
        return runOriginal;
    }

    private static void AfterLocalized(ValuableLovePotion? __state)
    {
        localizedPotion = __state;
    }

    private static bool Select(ValuableLovePotion potion, ref string result)
    {
        var avatar = PlayerAvatar.instance;
        var line = engine.Select(targetName(potion), avatar is not null && avatar ? holderName(avatar) : null);
        if (line == null)
            return true;

        result = line;
        return false;
    }
}
