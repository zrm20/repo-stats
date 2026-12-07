using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using BepInEx;
using HarmonyLib;

namespace RepoStats.Tracer;

[BepInPlugin(Id, "R.E.P.O. Stats Tracer", Version)]
public sealed class TracerPlugin : BaseUnityPlugin
{
    private const string Id = "repo-stats.tracer";
    private const string Version = "0.1.0";
    private const BindingFlags TargetFlags = BindingFlags.Instance | BindingFlags.Public |
        BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
    private static TracerPlugin? active;

    private readonly string session = Guid.NewGuid().ToString("N").Substring(0, 12);
    private readonly Dictionary<MethodBase, string[]> argumentNames = new();
    private readonly object logLock = new();
    private StreamWriter? log;
    private Harmony? harmony;
    private Func<bool>? isHost;
    private long sequence;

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
                    harmony!.Patch(method, prefix, postfix);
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

            __state = new Observation(DateTime.UtcNow, fields);
        }
        catch (Exception error)
        {
            tracer.WriteCaptureError(__originalMethod, error);
        }
    }

    private static void CaptureAfter(MethodBase __originalMethod, object __instance, Observation? __state)
    {
        if (__state == null || active is not TracerPlugin tracer)
            return;

        try
        {
            TraceFields.Capture(__originalMethod, __instance, __state.Fields, "after");
            string hook = $"{__originalMethod.DeclaringType?.Name}.{__originalMethod.Name}";
            tracer.Write(hook, __state.Fields.ToString(), __state.StartedAt);
        }
        catch (Exception error)
        {
            tracer.WriteCaptureError(__originalMethod, error);
        }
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
        public Observation(DateTime startedAt, StringBuilder fields)
        {
            StartedAt = startedAt;
            Fields = fields;
        }

        public DateTime StartedAt { get; }
        public StringBuilder Fields { get; }
    }
}
