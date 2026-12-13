using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace Aftermath.Prototype
{
    // Opt-in, main-thread diagnostics. No sampling or logging inside per-cell loops.
    public sealed class UrbanGenerationProfile : IDisposable
    {
        sealed class Entry { public string name; public int depth; public double inclusive, children; }
        readonly List<Entry> entries = new List<Entry>();
        readonly Stack<Entry> stack = new Stack<Entry>();
        readonly Stopwatch total = Stopwatch.StartNew();
        readonly string path;
        readonly Action<string> progress;
        bool disposed;
        string result = "Stopped before completion";
        static UrbanGenerationProfile active;
        public static string ReportPath => Path.GetFullPath(Path.Combine("Library", "Aftermath", "LastGenerationProfile.txt"));
        public UrbanGenerationProfile(string metadata, Action<string> progress = null)
        {
            if (active != null) throw new InvalidOperationException("A generation profile is already active.");
            this.progress = progress; path = ReportPath;
            try { Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllText(path, "AFTERMATH V1.5.5 / GENERATION PROFILE\n" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n" + metadata + "\nAll timings are main-thread wall-clock seconds.\n\n"); }
            catch (Exception ex) { UnityEngine.Debug.LogWarning("Aftermath profiler: " + ex.Message); }
            active = this;
        }
        void Append(string line) { try { File.AppendAllText(path, line + Environment.NewLine); } catch { /* Diagnostics must not stop generation. */ } }
        public static Scope Measure(string name) => new Scope(active, name);
        public struct Scope : IDisposable
        {
            readonly UrbanGenerationProfile owner;
            readonly Entry entry;
            readonly long started;
            internal Scope(UrbanGenerationProfile owner, string name)
            {
                this.owner = owner; entry = null; started = 0;
                if (owner == null) return;
                entry = new Entry { name = name, depth = owner.stack.Count };
                owner.entries.Add(entry); owner.stack.Push(entry);
                owner.Append($"[{owner.total.Elapsed.TotalSeconds:F3}s] START {new string(' ',entry.depth*2)}{name}");
                try { owner.progress?.Invoke(name); } catch { }
                started = Stopwatch.GetTimestamp();
            }
            public void Dispose()
            {
                if (owner == null || entry == null) return;
                entry.inclusive = (Stopwatch.GetTimestamp() - started) / (double)Stopwatch.Frequency;
                owner.stack.Pop();
                if (owner.stack.Count != 0) owner.stack.Peek().children += entry.inclusive;
                owner.Append($"[{owner.total.Elapsed.TotalSeconds:F3}s] END   {new string(' ',entry.depth*2)}{entry.name}: {entry.inclusive:F3}s");
            }
        }
        public void Complete(string message) { result = message; }
        public void Dispose()
        {
            if (disposed) return; disposed = true; total.Stop(); active = null;
            var b = new StringBuilder(); b.AppendLine("\nRESULT: " + result); b.AppendLine($"TOTAL WALL TIME: {total.Elapsed.TotalSeconds:F3}s");
            b.AppendLine("\nStage timings in execution order (inclusive / self):");
            foreach (var e in entries) b.AppendLine($"{new string(' ',e.depth*2)}{e.name}: {e.inclusive:F3}s / {Math.Max(0,e.inclusive-e.children):F3}s");
            var sorted = new List<Entry>(entries); sorted.Sort((a,c)=>(c.inclusive-c.children).CompareTo(a.inclusive-a.children));
            b.AppendLine("\nSlowest stages by self time (children excluded):");
            foreach (var e in sorted) b.AppendLine($"{Math.Max(0,e.inclusive-e.children):F3}s  {e.name}");
            string report = b.ToString(); Append(report); UnityEngine.Debug.Log("Aftermath generation profile\n" + report + "\nReport: " + path);
        }
    }
}
