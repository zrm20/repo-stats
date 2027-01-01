using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityObject = UnityEngine.Object;

namespace RepoStats.Tracer;

internal static class TraceFields
{
    internal static readonly string[] Targets =
    {
        "PlayerAvatar.Start",
        "PlayerAvatar.AddToStatsManagerForced",
        "PlayerCosmetics.SetupColorsLogic",
        "PlayerCosmetics.SetupColorsAllLogic",
        "PlayerAvatar.PlayerDeath",
        "PlayerAvatar.PlayerDeathRPC",
        "PlayerAvatar.ReviveRPC",
        "PlayerHealth.Hurt",
        "PlayerHealth.HurtOther",
        "PlayerHealth.UpdateHealthRPC",
        "ItemGun.ShootRPC",
        "ItemGun.ShootBulletRPC",
        "ItemMelee.Start",
        "HurtCollider.EnemyHurt",
        "EnemyHealth.Hurt",
        "EnemyHealth.HurtRPC",
        "EnemyHealth.DeathRPC",
        "EnemyHealth.DeathImpulseRPC",
        "ValuableObject.DollarValueSet",
        "ValuableObject.DollarValueSetRPC",
        "PhysGrabObject.GrabPlayerAddRPC",
        "PhysGrabObject.GrabPlayerRemoveRPC",
        "PhysGrabObjectImpactDetector.BreakRPC",
        "PhysGrabObjectImpactDetector.DestroyObject",
        "PhysGrabObjectImpactDetector.DestroyObjectRPC",
        "ExtractionPoint.ExtractionPointSurplus",
        "LevelGenerator.Start",
        "RunManager.ChangeLevel",
        "RunManager.UpdateLevel",
        "RunManager.RestartScene",
        "RunManager.ResetProgress",
        "StatsManager.RunStartStats",
        "StatsManager.LoadGame",
    };

    private static readonly Dictionary<(Type Type, string Name), MemberInfo?> Members = new();
    private static readonly FieldInfo? MetaManagerInstance = AccessTools.TypeByName("MetaManager")?.GetField("instance", AccessTools.all);
    private static readonly Type? ValuableType = AccessTools.TypeByName("ValuableObject");
    private static readonly Type? GrabObjectType = AccessTools.TypeByName("PhysGrabObject");
    private static readonly Type? MeleeType = AccessTools.TypeByName("ItemMelee");
    private static readonly Type? GunType = AccessTools.TypeByName("ItemGun");
    private static readonly Type? ItemAttributesType = AccessTools.TypeByName("ItemAttributes");
    private static readonly MethodInfo? AvatarFromPhotonId =
        AccessTools.Method("SemiFunc:PlayerAvatarGetFromPhotonID", new[] { typeof(int) });
    private static readonly Type? PhotonMessageInfoType = AccessTools.TypeByName("Photon.Pun.PhotonMessageInfo");
    private static readonly MethodInfo? MasterOnlyRpc = PhotonMessageInfoType == null ? null :
        AccessTools.Method("SemiFunc:MasterOnlyRPC", new[] { PhotonMessageInfoType });
    private static readonly MethodInfo? EnemyFromIndex =
        AccessTools.Method("SemiFunc:EnemyGetFromIndex", new[] { typeof(int) });

    internal static bool Capture(MethodBase method, object instance, StringBuilder fields, string phase)
    {
        string type = method.DeclaringType!.Name;
        bool isPhysicsHook = type == "PhysGrabObject" || type == "PhysGrabObjectImpactDetector";
        object? valuable = type switch
        {
            "ValuableObject" => instance,
            "PhysGrabObjectImpactDetector" => FindValuable(instance),
            "PhysGrabObject" => FindComponent(instance, ValuableType),
            _ => null,
        };
        if (isPhysicsHook && !IsPresent(valuable))
        {
            // These callbacks also fire for ordinary props.
            Add(fields, $"{phase}.valuable", null);
            return false;
        }

        Add(fields, $"{phase}.scene", SceneManager.GetActiveScene().name);
        Add(fields, $"{phase}.object", instance);
        AddNetworkId(fields, $"{phase}.object", instance);

        switch (type)
        {
            case "PlayerAvatar":
                AddPlayer(fields, $"{phase}.player", instance);
                AddMembers(fields, $"{phase}.player", instance, "deadSet", "isDisabled");
                AddMembers(fields, phase, Read(instance, "playerHealth"), "health", "maxHealth");
                break;
            case "PlayerHealth":
                AddPlayer(fields, $"{phase}.player", Read(instance, "playerAvatar"));
                AddMembers(fields, phase, instance, "health", "maxHealth", "healthSet");
                break;
            case "ItemGun":
                object? gunGrabObject = Read(instance, "physGrabObject");
                AddPlayer(fields, $"{phase}.lastGrabber", Read(gunGrabObject, "lastPlayerGrabbing"));
                break;
            case "EnemyHealth":
                AddMembers(fields, phase, instance, "healthCurrent", "health", "dead", "deadImpulse");
                object? enemy = Read(instance, "enemy");
                AddEnemy(fields, $"{phase}.enemy", enemy);
                AddPlayer(fields, $"{phase}.source", Read(instance, "onObjectHurtPlayer"));
                break;
            case "HurtCollider":
                AddMembers(fields, phase, instance, "enemyDamage", "playerDamage", "deathPit");
                AddPlayer(fields, $"{phase}.sourceOverride", Read(instance, "playerCausingHurtOverride"));
                object? grabSource = GrabObjectType == null || !IsPresent(instance) ? null :
                    (instance as Component)?.GetComponentInParent(GrabObjectType);
                AddPlayer(fields, $"{phase}.lastGrabber", Read(grabSource, "lastPlayerGrabbing"));
                break;
            case "RunManager":
                AddMembers(fields, phase, instance, "levelsCompleted", "levelCurrent",
                    "previousRunLevel", "restarting", "runEnded");
                break;
            case "StatsManager":
                AddMembers(fields, phase, instance, "saveFileCurrent");
                break;
        }

        if (IsPresent(valuable))
        {
            Add(fields, $"{phase}.valuable", valuable);
            AddMembers(fields, $"{phase}.valuable", valuable, "dollarValueOriginal", "dollarValueCurrent");
            object? grabObject = FindComponent(valuable, GrabObjectType);
            AddNetworkId(fields, $"{phase}.valuable", grabObject);
            AddPlayer(fields, $"{phase}.lastGrabber", Read(grabObject, "lastPlayerGrabbing"));
        }

        return true;
    }

    internal static void AddArgument(StringBuilder fields, string key, object? value)
    {
        Add(fields, key, value);
        if (value is int index && index >= 0 && key.EndsWith("enemyIndex",
                StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                AddEnemy(fields, key, EnemyFromIndex?.Invoke(null, new object[] { index }));
            }
            catch (TargetInvocationException error)
            {
                Add(fields, $"{key}.lookupError", error.InnerException?.Message ?? error.Message);
            }
        }

        switch (value?.GetType().Name)
        {
            case "PlayerAvatar":
                AddPlayer(fields, key, value);
                break;
            case "Enemy":
                AddEnemy(fields, key, value);
                break;
            case "PhotonMessageInfo":
                AddMembers(fields, $"{key}.sender", Read(value, "Sender"), "ActorNumber");
                break;
        }
    }

    private static void AddEnemy(StringBuilder fields, string key, object? enemy)
    {
        if (!IsPresent(enemy))
            return;

        Add(fields, $"{key}.object", enemy);
        AddNetworkId(fields, key, enemy);
        AddMembers(fields, key, Read(enemy, "EnemyParent") ?? Read(enemy, "enemyParent"),
            "enemyName", "enemyIndex");
    }

    internal static string? EnemyName(object? enemy) =>
        Read(Read(enemy, "EnemyParent") ?? Read(enemy, "enemyParent"), "enemyName") as string;

    internal static string? EnemyNameFromIndex(int index)
    {
        if (index < 0)
            return null;

        try
        {
            return EnemyName(EnemyFromIndex?.Invoke(null, new object[] { index }));
        }
        catch (TargetInvocationException)
        {
            // The game could not resolve the enemy. Keep the death without attribution.
            return null;
        }
    }

    private static void AddPlayer(StringBuilder fields, string key, object? player)
    {
        if (!IsPresent(player))
            return;

        Add(fields, $"{key}.object", player);
        AddMembers(fields, key, player, "steamID", "playerName", "isLocal");
        AddNetworkId(fields, key, player);
    }

    private static void AddNetworkId(StringBuilder fields, string key, object? instance)
    {
        AddMembers(fields, key, Read(instance, "photonView"), "ViewID", "OwnerActorNr");
    }

    private static void AddMembers(StringBuilder fields, string prefix, object? instance, params string[] names)
    {
        foreach (string name in names)
        {
            object? value = Read(instance, name);
            if (value != null)
                Add(fields, $"{prefix}.{name}", value);
        }
    }

    internal static object? ColorAvatar(object cosmetics)
    {
        object? avatar = Read(Read(cosmetics, "playerAvatarVisuals"), "playerAvatar");
        return ReferenceEquals(Read(avatar, "playerCosmetics"), cosmetics) ? avatar : null;
    }

    internal static string? CharacterColor(object avatar)
    {
        // SemiFunc.PlayerGetColorMain uses the palette index in body slot 5.
        // The game initializes the slot to -1 until cosmetics arrive.
        const int bodySlot = 5;
        object? cosmetics = Read(avatar, "playerCosmetics");
        if (Read(cosmetics, "colorsEquipped") is not int[] equipped || equipped.Length <= bodySlot)
            return null;

        int index = equipped[bodySlot];
        if (index < 0 || Read(MetaManagerInstance?.GetValue(null), "colors") is not System.Collections.IList palette ||
            index >= palette.Count || Read(palette[index], "color") is not Color color)
            return null;

        return "#" + ColorUtility.ToHtmlStringRGB(color);
    }

    internal static object? LastGrabber(object impactDetector) =>
        Read(FindComponent(FindValuable(impactDetector), GrabObjectType), "lastPlayerGrabbing");

    internal static object? WeaponGrabber(object weapon) =>
        Read(Read(weapon, "physGrabObject") ?? ParentComponent(weapon, GrabObjectType), "lastPlayerGrabbing");

    internal static object? AvatarFromView(int viewId) => viewId > 0
        ? AvatarFromPhotonId?.Invoke(null, new object[] { viewId })
        : null;

    internal static bool IsMasterRpc(object[] args) =>
        args.Length > 0 && args[args.Length - 1]?.GetType() == PhotonMessageInfoType &&
        MasterOnlyRpc?.Invoke(null, new[] { args[args.Length - 1] }) is true;

    internal static object? MeleeWeapon(object collider)
    {
        object? melee = ParentComponent(collider, MeleeType);
        return ReferenceEquals(Read(melee, "hurtCollider"), collider) ? melee : null;
    }
    internal static object? GunWeapon(object collider) => ParentComponent(collider, GunType);

    internal static string WeaponName(object weapon)
    {
        object? attributes = Read(weapon, "itemAttributes") ??
            ParentComponent(weapon, ItemAttributesType);
        if (Read(attributes, "itemName") is string name && !string.IsNullOrWhiteSpace(name))
            return name;

        string prefab = (weapon as Component)?.name ?? weapon.GetType().Name;
        const string cloneSuffix = "(Clone)";
        return prefab.EndsWith(cloneSuffix, StringComparison.Ordinal)
            ? prefab.Substring(0, prefab.Length - cloneSuffix.Length).TrimEnd()
            : prefab;
    }

    private static object? ParentComponent(object instance, Type? type) =>
        type != null && instance is Component component && component != null
            ? component.GetComponentInParent(type)
            : null;

    private static object? FindValuable(object impactDetector) =>
        Read(impactDetector, "valuableObject") ?? FindComponent(impactDetector, ValuableType);

    internal static object? Read(object? instance, string name)
    {
        if (!IsPresent(instance))
            return null;

        Type type = instance!.GetType();
        var key = (type, name);
        if (!Members.TryGetValue(key, out MemberInfo? member))
        {
            member = (MemberInfo?)AccessTools.Field(type, name) ?? AccessTools.Property(type, name);
            Members.Add(key, member);
        }

        return member switch
        {
            FieldInfo field => field.GetValue(instance),
            PropertyInfo property when property.GetIndexParameters().Length == 0 => property.GetValue(instance),
            _ => null,
        };
    }

    private static object? FindComponent(object? instance, Type? type)
    {
        return type != null && instance is Component component && component != null
            ? component.GetComponent(type)
            : null;
    }

    private static bool IsPresent(object? value)
    {
        return value is UnityObject component ? component != null : value != null;
    }

    internal static void Add(StringBuilder fields, string key, object? value)
    {
        fields.Append(' ').Append(key).Append('=').Append(Format(value));
    }

    internal static string Format(object? value)
    {
        return value switch
        {
            null => "null",
            string text => Quote(text),
            bool boolean => boolean ? "true" : "false",
            Enum choice => Quote(choice.ToString()),
            UnityObject component when component != null =>
                Quote($"{component.name}#{component.GetInstanceID()}"),
            UnityObject => "destroyed",
            Vector3 position => Quote(FormattableString.Invariant($"({position.x:R},{position.y:R},{position.z:R})")),
            IFormattable number when value.GetType().IsPrimitive || value is decimal =>
                number.ToString(null, CultureInfo.InvariantCulture),
            _ => Quote(value.GetType().Name),
        };
    }

    private static string Quote(string text)
    {
        var result = new StringBuilder(text.Length + 2).Append('"');
        foreach (char character in text)
        {
            if (character == '"' || character == '\\')
                result.Append('\\').Append(character);
            else if (char.IsControl(character) || character == '\u2028' || character == '\u2029')
                result.Append("\\u").Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
            else
                result.Append(character);
        }
        return result.Append('"').ToString();
    }
}
