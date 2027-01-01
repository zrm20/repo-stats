using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using BepInEx;
using HarmonyLib;

namespace RepoStats.Tracer;

[BepInPlugin(Id, "R.E.P.O. Stats Tracer", Version)]
public sealed class TracerPlugin : BaseUnityPlugin
{
    private const string Id = "repo-stats.tracer";
    private const string Version = "0.1.3";
    private static readonly TimeSpan EnemyCreditWindow = TimeSpan.FromSeconds(5);
    private const BindingFlags TargetFlags = BindingFlags.Instance | BindingFlags.Public |
        BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
    private static TracerPlugin? active;

    private readonly string session = Guid.NewGuid().ToString("N").Substring(0, 12);
    private readonly Dictionary<MethodBase, string[]> argumentNames = new();
    private readonly Dictionary<object, (DateTime Time, string Enemy)> lastEnemyHits = new();
    private readonly object logLock = new();
    private StreamWriter? log;
    private Harmony? harmony;
    private Func<bool>? isHost;
    private Func<bool>? isPlayableLevel;
    private FieldInfo? statsManagerInstance;
    private string? loadedSave;
    private long sequence;
    private RoundStore? roundStore;
    private WeaponUse? activeHit;
    private object? activeAttacker;
    private readonly Dictionary<object, (string? Id, string? Name)> lethalHits = new();
    private readonly ConditionalWeakTable<object, WeaponUse> projectileColliders = new();
    private readonly ConditionalWeakTable<object, object> meleeColliders = new();
    private readonly Dictionary<object, Observation> activeEnemyDamage = new();

    private void Awake()
    {
        try
        {
            string path = Path.Combine(Paths.BepInExRootPath, "RepoStats.Tracer.log");
            log = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite),
                new UTF8Encoding(false)) { AutoFlush = true };
            active = this;
            Write("session.start", $"tracerVersion={Version} gameVersion={TraceFields.Format(UnityEngine.Application.version)} " +
                $"unityVersion={TraceFields.Format(UnityEngine.Application.unityVersion)}");

            isHost = AccessTools.Method("SemiFunc:IsMasterClientOrSingleplayer", Type.EmptyTypes)
                ?.CreateDelegate(typeof(Func<bool>)) as Func<bool>;
            if (isHost == null)
            {
                Write("tracer.disabled", "reason=\"host check unavailable\"");
                Logger.LogWarning("Stats tracer disabled because it cannot identify the host.");
                return;
            }

            isPlayableLevel = AccessTools.Method("SemiFunc:RunIsLevel", Type.EmptyTypes)
                ?.CreateDelegate(typeof(Func<bool>)) as Func<bool>;
            statsManagerInstance = AccessTools.TypeByName("StatsManager")?.GetField("instance", AccessTools.all);

            harmony = new Harmony(Id);
            int installed = 0;
            foreach (string target in TraceFields.Targets)
                installed += Install(target);

            Write("tracer.ready", $"installed={installed}");
            Logger.LogInfo($"Stats tracer installed {installed} hooks. Log file: {path}");
        }
        catch (Exception error)
        {
            Logger.LogWarning($"Stats tracer initialization failed: {error}");
        }
    }

    private int Install(string target)
    {
        int separator = target.IndexOf('.');
        string typeName = target.Substring(0, separator);
        string methodName = target.Substring(separator + 1);
        int installed = 0;
        bool found = false;
        try
        {
            Type? type = AccessTools.TypeByName(typeName);
            foreach (MethodInfo method in type?.GetMethods(TargetFlags) ?? Array.Empty<MethodInfo>())
            {
                if (method.Name != methodName || method.IsAbstract || method.ContainsGenericParameters)
                    continue;

                found = true;
                string signature = method.ToString() ?? target;
                try
                {
                    argumentNames.Add(method, Array.ConvertAll(method.GetParameters(), parameter =>
                        parameter.Name ?? $"arg{parameter.Position}"));
                    var prefix = new HarmonyMethod(typeof(TracerPlugin), nameof(CaptureBefore));
                    var postfix = new HarmonyMethod(typeof(TracerPlugin), nameof(CaptureAfter));
                    var finalizer = target is "HurtCollider.EnemyHurt" or "EnemyHealth.Hurt"
                        ? new HarmonyMethod(typeof(TracerPlugin), nameof(RestoreWeaponContext)) : null;
                    harmony!.Patch(method, prefix, postfix, finalizer: finalizer);
                    installed++;
                    Write("hook.installed", $"target={target} signature={TraceFields.Format(signature)}");
                }
                catch (Exception error)
                {
                    argumentNames.Remove(method);
                    Write("hook.failed", $"target={target} signature={TraceFields.Format(signature)} error={TraceFields.Format(error.Message)}");
                }
            }
        }
        catch (Exception error)
        {
            Write("hook.failed", $"target={target} error={TraceFields.Format(error.Message)}");
        }

        if (!found)
            Write("hook.missing", $"target={target}");
        return installed;
    }

    private static void CaptureBefore(MethodBase __originalMethod, object __instance, object[] __args,
        out Observation? __state)
    {
        __state = null;
        TracerPlugin? tracer = active;
        if (tracer == null || tracer.log == null)
            return;

        try
        {
            if (tracer.isHost?.Invoke() != true ||
                !tracer.argumentNames.TryGetValue(__originalMethod, out string[]? names))
                return;

            var fields = new StringBuilder();
            if (!TraceFields.Capture(__originalMethod, __instance, fields, "before"))
                return;

            for (int i = 0; i < __args.Length; i++)
                TraceFields.AddArgument(fields, $"arg.{names[i]}", __args[i]);

            bool wasAlive = __originalMethod.DeclaringType?.Name switch
            {
                "PlayerAvatar" when __originalMethod.Name == "PlayerDeathRPC" =>
                    TraceFields.Read(__instance, "deadSet") is false,
                "EnemyHealth" when __originalMethod.Name == "DeathImpulseRPC" =>
                    TraceFields.Read(__instance, "dead") is false,
                _ => false
            };
            int? healthBefore = __originalMethod.DeclaringType?.Name == "PlayerHealth" &&
                __originalMethod.Name == "Hurt" ? TraceFields.Read(__instance, "health") as int? : null;
            __state = new Observation(DateTime.UtcNow, fields, wasAlive, healthBefore)
            {
                WasRestarting = __originalMethod.DeclaringType?.Name == "RunManager" &&
                    __originalMethod.Name == "ChangeLevel" && TraceFields.Read(__instance, "restarting") is true
            };
            tracer.CaptureWeaponContext($"{__originalMethod.DeclaringType?.Name}.{__originalMethod.Name}",
                __instance, __args, __state);
        }
        catch (Exception error)
        {
            tracer.WriteCaptureError(__originalMethod, error);
        }
    }

    private void CaptureWeaponContext(string hook, object instance, object[] args, Observation state)
    {
        if (roundStore == null)
            return;

        switch (hook)
        {
            case "ItemGun.ShootRPC" when TraceFields.IsMasterRpc(args):
                state.Weapon = new WeaponUse(instance, TraceFields.WeaponGrabber(instance), false);
                break;
            case "ItemGun.ShootBulletRPC" when TraceFields.IsMasterRpc(args):
                object? shooter = args.Length >= 3 && args[2] is int viewId
                    ? TraceFields.AvatarFromView(viewId) : null;
                state.Weapon = new WeaponUse(instance, shooter ?? TraceFields.WeaponGrabber(instance), false);
                state.PreviousCollider = TraceFields.Read(instance, "hurtCollider");
                break;
            case "HurtCollider.EnemyHurt":
                object? player = TraceFields.Read(instance, "playerCausingHurtOverride") ??
                    TraceFields.Read(instance, "playerCausingHurt");
                WeaponUse? source = null;
                if (projectileColliders.TryGetValue(instance, out WeaponUse? projectile))
                    source = projectile;
                else if (TraceFields.MeleeWeapon(instance) is object melee || meleeColliders.TryGetValue(instance, out melee))
                    source = new WeaponUse(melee, player ?? TraceFields.WeaponGrabber(melee), true);
                else if (TraceFields.GunWeapon(instance) is object gunWeapon)
                    source = new WeaponUse(gunWeapon, player ?? TraceFields.WeaponGrabber(gunWeapon), false);
                state.RestoreHit = true;
                state.PreviousWeapon = activeHit;
                state.PreviousAttacker = activeAttacker;
                activeHit = source;
                activeAttacker = player;
                break;
            case "EnemyHealth.Hurt" when
                TraceFields.Read(instance, "healthCurrent") is int health && health > 0:
                if (activeEnemyDamage.TryAdd(instance, state))
                {
                    lethalHits.Remove(instance);
                    state.OwnsEnemyDamage = true;
                    state.EnemyHealthBefore = health;
                    state.Weapon = activeHit;
                    state.Attacker = activeAttacker;
                }
                break;
        }
    }

    private static void RestoreWeaponContext(object __instance, Observation? __state)
    {
        if (__state == null || active is not TracerPlugin tracer)
            return;
        if (__state.RestoreHit)
        {
            tracer.activeHit = __state.PreviousWeapon;
            tracer.activeAttacker = __state.PreviousAttacker;
        }
        if (__state.OwnsEnemyDamage)
            tracer.activeEnemyDamage.Remove(__instance);
    }

    private static void CaptureAfter(MethodBase __originalMethod, object __instance, object[] __args, Observation? __state)
    {
        if (__state == null || active is not TracerPlugin tracer)
            return;

        try
        {
            TraceFields.Capture(__originalMethod, __instance, __state.Fields, "after");
            string hook = $"{__originalMethod.DeclaringType?.Name}.{__originalMethod.Name}";
            tracer.Write(hook, __state.Fields.ToString(), __state.StartedAt);
            tracer.RecordRoundStats(hook, __instance, __args, __state);
        }
        catch (Exception error)
        {
            tracer.WriteCaptureError(__originalMethod, error);
        }
    }

    private void RecordRoundStats(string hook, object instance, object[] args, Observation observation)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return;

        try
        {
            DateTime startedAt = observation.StartedAt;
            switch (hook)
            {
                case "ItemGun.ShootRPC" when observation.Weapon is WeaponUse shot:
                    RecordWeapon("shot", shot, 0, startedAt);
                    break;
                case "ItemGun.ShootBulletRPC" when observation.Weapon is WeaponUse gun &&
                    TraceFields.Read(instance, "hurtCollider") is object projectile &&
                    !ReferenceEquals(projectile, observation.PreviousCollider):
                    projectileColliders.Remove(projectile);
                    projectileColliders.Add(projectile, gun);
                    break;
                case "ItemMelee.Start" when TraceFields.Read(instance, "hurtCollider") is object melee:
                    meleeColliders.Remove(melee);
                    meleeColliders.Add(melee, instance);
                    break;
                case "EnemyHealth.Hurt" when observation.OwnsEnemyDamage &&
                    TraceFields.Read(instance, "healthCurrent") is int remaining:
                    int damage = observation.EnemyHealthBefore - Math.Max(remaining, 0);
                    if (remaining <= 0 && TraceFields.Read(instance, "dead") is false)
                    {
                        var killer = observation.Killer();
                        if (!string.IsNullOrWhiteSpace(killer.Id))
                            lethalHits[instance] = killer;
                    }
                    if (damage > 0 && observation.Weapon is WeaponUse hitWeapon)
                        RecordWeapon(hitWeapon.Melee ? "melee_hit" : "gun_hit", hitWeapon, damage, startedAt);
                    break;
                case "RunManager.ChangeLevel" when args.Length == 3 &&
                    !observation.WasRestarting &&
                    TraceFields.Read(instance, "restarting") is true:
                    lastEnemyHits.Clear();
                    lethalHits.Clear();
                    bool playable = isPlayableLevel?.Invoke() ?? args[2]?.ToString() == "RunLevel";
                    string? destination = (TraceFields.Read(instance, "levelCurrent") as UnityEngine.Object)?.name;
                    bool betweenRounds = destination == "Level - Lobby" ||
                        destination == "Level - Shop" || destination?.StartsWith("Level - Shop ", StringComparison.Ordinal) == true;
                    if (playable && destination != null)
                    {
                        roundStore ??= OpenRoundStore();
                        if (loadedSave != null && TraceFields.Read(instance, "levelsCompleted") is int completedLevels)
                            roundStore.ResumeRun(loadedSave, completedLevels, startedAt);
                        loadedSave = null;
                    }
                    roundStore?.RememberSave(CurrentSave());
                    roundStore?.ChangeLevel(playable ? destination : null, betweenRounds,
                        args[0] is true, args[1] is true, startedAt);
                    break;
                case "RunManager.ResetProgress":
                    lastEnemyHits.Clear();
                    lethalHits.Clear();
                    loadedSave = null;
                    roundStore?.EndRun("reset", "interrupted", startedAt);
                    break;
                case "StatsManager.LoadGame":
                    loadedSave = TraceFields.Read(instance, "saveFileCurrent") as string;
                    break;
                case "LevelGenerator.Start":
                    lastEnemyHits.Clear();
                    lethalHits.Clear();
                    roundStore?.StartRound(startedAt, CurrentSave());
                    break;
                case "PlayerAvatar.AddToStatsManagerForced" when args.Length == 2:
                    roundStore?.RecordPlayer(args[1] as string, args[0] as string,
                        TraceFields.CharacterColor(instance));
                    break;
                case "PlayerCosmetics.SetupColorsLogic":
                case "PlayerCosmetics.SetupColorsAllLogic":
                    if (roundStore != null && TraceFields.ColorAvatar(instance) is object avatar &&
                        TraceFields.CharacterColor(avatar) is string color)
                    {
                        roundStore.RecordPlayer(TraceFields.Read(avatar, "steamID") as string,
                            TraceFields.Read(avatar, "playerName") as string, color);
                    }
                    break;
                case "EnemyHealth.DeathImpulseRPC" when roundStore != null && observation.WasAlive &&
                    TraceFields.Read(instance, "dead") is true:
                    lethalHits.Remove(instance, out var creditedKiller);
                    if (activeEnemyDamage.TryGetValue(instance, out var lethalDamage) &&
                        TraceFields.Read(instance, "healthCurrent") is int finalHealth && finalHealth <= 0)
                        creditedKiller = lethalDamage.Killer();
                    roundStore.RecordEnemyEvent("enemy_death",
                        TraceFields.EnemyName(TraceFields.Read(instance, "enemy")), startedAt,
                        killerId: creditedKiller.Id, killerName: creditedKiller.Name);
                    break;
                case "PlayerHealth.Hurt" when args.Length >= 3 && args[2] is int hurtEnemyIndex &&
                    observation.HealthBefore is int healthBefore &&
                    TraceFields.Read(instance, "health") is int healthAfter && healthAfter > 0 &&
                    healthAfter < healthBefore && TraceFields.Read(instance, "playerAvatar") is object hurtAvatar:
                    string? attacker = TraceFields.EnemyNameFromIndex(hurtEnemyIndex);
                    if (!string.IsNullOrWhiteSpace(attacker) &&
                        (!lastEnemyHits.TryGetValue(hurtAvatar, out var previousHit) || startedAt >= previousHit.Time))
                        lastEnemyHits[hurtAvatar] = (startedAt, attacker!);
                    break;
                case "PlayerAvatar.PlayerDeathRPC" when observation.WasAlive &&
                    args.Length > 0 && args[0] is int enemyIndex && TraceFields.Read(instance, "deadSet") is true:
                    string? enemy = TraceFields.EnemyNameFromIndex(enemyIndex);
                    if (lastEnemyHits.Remove(instance, out var hit) && string.IsNullOrWhiteSpace(enemy) &&
                        startedAt >= hit.Time && startedAt - hit.Time <= EnemyCreditWindow)
                        enemy = hit.Enemy;
                    roundStore?.RecordEnemyEvent("player_death", enemy, startedAt,
                        TraceFields.Read(instance, "steamID") as string, TraceFields.Read(instance, "playerName") as string);
                    break;
                case "PhysGrabObjectImpactDetector.BreakRPC" when args.Length == 5 &&
                    args[0] is float amount && args[3] is true && roundStore != null:
                    object? grabber = TraceFields.LastGrabber(instance);
                    roundStore.RecordValueLoss(amount, TraceFields.Read(grabber, "steamID") as string,
                        TraceFields.Read(grabber, "playerName") as string, startedAt);
                    break;
            }
        }
        catch (Exception error)
        {
            Logger.LogWarning($"Stats database could not record {hook}: {error.Message}");
        }
    }

    private void RecordWeapon(string kind, WeaponUse source, int damage, DateTime time) =>
        roundStore?.RecordWeaponEvent(kind, source.Name, damage, time, source.PlayerId, source.PlayerName);

    private string? CurrentSave() =>
        TraceFields.Read(statsManagerInstance?.GetValue(null), "saveFileCurrent") as string;

    private RoundStore OpenRoundStore()
    {
        string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RepoStats");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "stats.db");
        var store = new RoundStore(path);
        Logger.LogInfo($"Stats database: {path}");
        return store;
    }

    private void WriteCaptureError(MethodBase method, Exception error)
    {
        Write("capture.error", $"target={method.DeclaringType?.Name}.{method.Name} error={TraceFields.Format(error.Message)}");
    }

    private void Write(string hook, string fields, DateTime? startedAt = null)
    {
        lock (logLock)
        {
            if (log == null)
                return;

            try
            {
                string timestamp = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
                string started = startedAt?.ToString("O", CultureInfo.InvariantCulture) ?? timestamp;
                log.WriteLine($"{timestamp} session={session} seq={++sequence} hook={hook} started={started} {fields.TrimStart()}");
            }
            catch (IOException error)
            {
                Logger.LogWarning($"Stats tracer stopped writing: {error.Message}");
                CloseLog();
            }
        }
    }

    private void OnDestroy()
    {
        if (!ReferenceEquals(active, this))
            return;

        active = null;
        try
        {
            harmony?.UnpatchSelf();
        }
        finally
        {
            try
            {
                roundStore?.RememberSave(CurrentSave());
                roundStore?.EndRun("interrupted", "interrupted", DateTime.UtcNow);
            }
            catch (Exception error)
            {
                Logger.LogWarning($"Stats database could not close the run: {error.Message}");
            }
            finally
            {
                roundStore?.Dispose();
            }

            Write("session.end", "");
            CloseLog();
        }
    }

    private void CloseLog()
    {
        lock (logLock)
        {
            try
            {
                log?.Dispose();
            }
            catch (IOException error)
            {
                Logger.LogWarning($"Stats tracer could not close its log: {error.Message}");
            }
            finally
            {
                log = null;
            }
        }
    }

    private sealed class Observation
    {
        public Observation(DateTime startedAt, StringBuilder fields, bool wasAlive, int? healthBefore)
        {
            StartedAt = startedAt;
            Fields = fields;
            WasAlive = wasAlive;
            HealthBefore = healthBefore;
        }

        public DateTime StartedAt { get; }
        public StringBuilder Fields { get; }
        public bool WasAlive { get; }
        public int? HealthBefore { get; }
        public bool WasRestarting { get; set; }
        public WeaponUse? Weapon { get; set; }
        public WeaponUse? PreviousWeapon { get; set; }
        public object? Attacker { get; set; }
        public object? PreviousAttacker { get; set; }
        public object? PreviousCollider { get; set; }
        public bool RestoreHit { get; set; }
        public bool OwnsEnemyDamage { get; set; }
        public int EnemyHealthBefore { get; set; }

        public (string? Id, string? Name) Killer() => (
            Weapon?.PlayerId ?? TraceFields.Read(Attacker, "steamID") as string,
            Weapon?.PlayerId != null ? Weapon.PlayerName : TraceFields.Read(Attacker, "playerName") as string);
    }

    private sealed class WeaponUse
    {
        public WeaponUse(object weapon, object? player, bool melee)
        {
            Name = TraceFields.WeaponName(weapon);
            PlayerId = TraceFields.Read(player, "steamID") as string;
            PlayerName = TraceFields.Read(player, "playerName") as string;
            Melee = melee;
        }

        public string Name { get; }
        public string? PlayerId { get; }
        public string? PlayerName { get; }
        public bool Melee { get; }
    }
}
