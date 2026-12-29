#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using UnityEngine;
using UnityEngine.Profiling;
using Unity.Profiling;
using UnityEngine.SceneManagement;

// Opt-in QA only. No UI, saved components, input overrides or timing changes.
// Player: Development Build -demoPerf. In an open Editor, run the exact test
// Subject42GoldenPathTests.ProfileLateCombatFromBunker or use -demoSoak -demoPerf.
public sealed class Subject42CombatProbe : MonoBehaviour
{
    public static bool Requested => Array.IndexOf(Environment.GetCommandLineArgs(), "-demoPerf") >= 0;

#if !UNITY_EDITOR
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void StartPlayerProbe()
    {
        if (!Requested) return;
        if (!PlayerPrefs.IsSandboxActive) PlayerPrefs.BeginSandbox(true);
        Attach();
    }
#endif

    public static Subject42CombatProbe Attach()
    {
        if (!PlayerPrefs.IsFreshSandbox)
            throw new InvalidOperationException("The combat probe requires an isolated, fresh profile.");
        var host = new GameObject(nameof(Subject42CombatProbe));
        DontDestroyOnLoad(host);
        var probe = host.AddComponent<Subject42CombatProbe>();
        Debug.Log($"[DemoProbe] editor={Application.isEditor} sandbox=fresh");
        return probe;
    }

    // Fixed storage. There is no per-frame sorting, string formatting or file IO.
    public sealed class Window
    {
        private readonly int[] ms = new int[1002];
        public int Count { get; private set; }
        public double Seconds { get; private set; }
        public int Over33 { get; private set; }
        public int PeakEnemies { get; private set; }
        public float WorstMs { get; private set; }

        public void Add(float dt, int enemies)
        {
            if (!(dt > 0f) || float.IsInfinity(dt)) return;
            float elapsed = dt * 1000f;
            ms[Mathf.CeilToInt(Mathf.Min(1001f, elapsed))]++;
            Count++;
            Seconds += dt;
            if (dt > 1f / 30f) Over33++;
            WorstMs = Mathf.Max(WorstMs, elapsed);
            PeakEnemies = Mathf.Max(PeakEnemies, enemies);
        }

        // Upper edge in ms. The overflow bin 1001 means strictly above 1000 ms.
        public int P95()
        {
            int rank = (int)Math.Ceiling(Count * .95);
            for (int i = 0; i < ms.Length; i++)
                if ((rank -= ms[i]) <= 0) return i;
            return 0;
        }

        public void Clear()
        {
            Array.Clear(ms, 0, ms.Length);
            Count = Over33 = PeakEnemies = 0;
            Seconds = WorstMs = 0;
        }
    }

    // Unity's delta and the monotonic interval between two LateUpdates have
    // different boundaries. Keep both maxima independently, plus their neighbours.
    public struct Interval
    {
        public int Frame, Enemies, Collections;
        public float SectorTime;
        public double UnityMs, WallMs, ToUpdateMs, ThreadCpuMs;
        public long AllocatedBytes;

        public override string ToString() => FormattableString.Invariant(
            $"frame={Frame} t={SectorTime:F2} unityMs={UnityMs:F2} lateToLateMs={WallMs:F2} lateToUpdateMs={ToUpdateMs:F2} updateToLateMs={WallMs-ToUpdateMs:F2} threadCpuMs={ThreadCpuMs:F2} gc={Collections} unityFrameBytes={AllocatedBytes} enemies={Enemies}");
    }

    public struct Peak
    {
        public Interval Before { get; private set; }
        public Interval Sample { get; private set; }
        public Interval After { get; private set; }

        internal void Observe(Interval previous, Interval current, bool higher)
        {
            if (higher)
            {
                Sample = current;
                Before = previous.Frame + 1 == current.Frame ? previous : default;
                After = default;
            }
            else if (current.Frame == Sample.Frame + 1) After = current;
        }

        internal void Write(int run, int sector, int phase, string source)
        {
            string prefix = $"[DemoHitch] run={run} sector={sector} boss={phase} peak={source}";
            if (Before.Frame > 0) Debug.Log($"{prefix} at=-1 {Before}");
            Debug.Log($"{prefix} at=0 {Sample}");
            if (After.Frame > 0) Debug.Log($"{prefix} at=1 {After}");
        }
    }

    public sealed class Peaks
    {
        private const double BudgetMs = 1000d / 30d;
        private Interval previous;
        private Peak unity, wall;
        public Peak UnityPeak => unity;
        public Peak WallPeak => wall;
        public int WallOver33 { get; private set; }

        public void Add(Interval sample)
        {
            if (sample.WallMs > BudgetMs) WallOver33++;
            unity.Observe(previous, sample, sample.UnityMs > unity.Sample.UnityMs);
            wall.Observe(previous, sample, sample.WallMs > wall.Sample.WallMs);
            previous = sample;
        }

        public void Report(int run, int sector, int phase)
        {
            bool reportedUnity = unity.Sample.UnityMs > BudgetMs;
            if (reportedUnity) unity.Write(run, sector, phase, "unity");
            if (WallOver33 > 0 && (!reportedUnity || wall.Sample.Frame != unity.Sample.Frame))
                wall.Write(run, sector, phase, "clock");
        }

        public void Clear()
        {
            previous = default;
            unity = wall = default;
            WallOver33 = 0;
        }
    }

    // CPU time is coarse (Windows scheduler ticks). A zero sample cannot prove
    // the thread was idle. No native calls in builds without the opt-in probe.
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentThread();
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool GetThreadTimes(IntPtr thread, out long created, out long exited, out long kernel, out long user);
#endif
    private static long ThreadCpuTicks()
    {
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
        if (GetThreadTimes(GetCurrentThread(), out _, out _, out long kernel, out long user))
            return kernel + user;
#endif
        return -1;
    }

    private readonly Peaks peaks = new Peaks();
    private const double CpuTicksPerMs = TimeSpan.TicksPerMillisecond;
    private static double Ms(long ticks) => ticks * 1000d / System.Diagnostics.Stopwatch.Frequency;
    private long updateAt, lastLate, lastCpu;
    // Unity's Mono can return zero even for known allocations via the .NET
    // thread counter. This marker covers the last completed Unity frame.
    private ProfilerRecorder allocatedInFrame;
    private long peakAllocated = -1;
    private void Awake()
    {
        allocatedInFrame = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 1);
    }
    private int updateFrame, lastCollections;
    private float lastSectorTime;

    private void Update()
    {
        updateFrame = Time.frameCount;
        updateAt = System.Diagnostics.Stopwatch.GetTimestamp();
    }

    // Totals remain available to the Editor test after per-phase summaries are flushed.
    public int SectorFourFrames { get; private set; }
    public int SectorFiveFrames { get; private set; }
    public int FirstPhaseFrames { get; private set; }
    public int SecondPhaseFrames { get; private set; }
    private readonly Window frames = new Window();
    private int runId, sector, phase, width, height, lastFrame = -2;
    private int previousEnemies;
    private int sceneHandle = int.MinValue;
    private bool inBunker, bunkerRecorded;
    private BossRocketAttack guardian;

    private void LateUpdate()
    {
        var run = RunStateManager.Instance;
        var flow = RunFlowController.Instance;
        if (SceneTransitionOverlay.IsTransitioning || !PlayerPrefs.IsFreshSandbox ||
            (!Application.isBatchMode && !Application.isFocused)) return;

        var scene = SceneManager.GetActiveScene();
        if (sceneHandle != scene.handle)
        {
            sceneHandle = scene.handle;
            inBunker = scene.name == RunEndService.BunkerSceneName;
            bunkerRecorded = false;
            Flush();
        }
        if (inBunker)
        {
            if (!bunkerRecorded && run != null)
            {
                bunkerRecorded = true;
                Debug.Log($"[DemoBunker] run={run.RunId} managed={GC.GetTotalMemory(false)} unity={Profiler.GetTotalAllocatedMemoryLong()} gc0={GC.CollectionCount(0)} enemies={EnemyHealth.ActiveInstances.Count} keys={PlayerPrefs.SandboxChangedKeys}");
            }
            return;
        }
        if (run == null || flow == null || run.SuppressPersistentProgress ||
            run.IsRunEnded || run.CurrentLevel < 1 || Time.timeScale != 1f ||
            (flow.Phase != RunPhase.NormalSector && flow.Phase != RunPhase.FinalBossCombat)) return;

        int nextPhase = 0;
        if (flow.Phase == RunPhase.FinalBossCombat)
        {
            var boss = flow.FinalBoss;
            if (boss == null || boss.IsDead) return;
            if (guardian == null || guardian.gameObject != boss.gameObject)
                guardian = boss.GetComponent<BossRocketAttack>();
            if (guardian == null) return;
            nextPhase = guardian.SecondPhase ? 2 : 1;
        }
        if (runId != run.RunId || sector != run.CurrentLevel || phase != nextPhase ||
            width != Screen.width || height != Screen.height)
        {
            Flush();
            runId = run.RunId;
            sector = run.CurrentLevel;
            phase = nextPhase;
            width = Screen.width;
            height = Screen.height;
            return; // discard the frame used to write the previous summary
        }
        // unscaledDeltaTime describes a frame interval. Reject intervals crossing
        // a pause, transition, speed change, loss of focus or a phase boundary.
        long late = System.Diagnostics.Stopwatch.GetTimestamp();
        long cpu = ThreadCpuTicks();
        int collections = GC.CollectionCount(0);
        if (lastFrame + 1 == Time.frameCount && updateFrame == Time.frameCount)
        {
            frames.Add(Time.unscaledDeltaTime, previousEnemies);
            long allocated = allocatedInFrame.Valid && allocatedInFrame.Count > 0 ? allocatedInFrame.LastValue : -1;
            peakAllocated = Math.Max(peakAllocated, allocated);
            peaks.Add(new Interval
            {
                Frame = Time.frameCount, SectorTime = lastSectorTime, Enemies = previousEnemies,
                UnityMs = Time.unscaledDeltaTime * 1000d,
                WallMs = Ms(late - lastLate), ToUpdateMs = Ms(updateAt - lastLate),
                ThreadCpuMs = cpu < 0 || lastCpu < 0 ? -1 : (cpu - lastCpu) / CpuTicksPerMs,
                Collections = collections - lastCollections, AllocatedBytes = allocated
            });
        }
        lastSectorTime = flow.SectorElapsedTime;
        lastLate = late;
        lastCpu = cpu;
        lastCollections = collections;
        previousEnemies = EnemyHealth.ActiveInstances.Count;
        lastFrame = Time.frameCount;
    }

    private void Flush()
    {
        lastFrame = -2;
        if (frames.Count == 0) return;
        if (phase == 2) SecondPhaseFrames += frames.Count;
        else if (phase == 1) FirstPhaseFrames += frames.Count;
        else if (sector == 5) SectorFiveFrames += frames.Count;
        else if (sector == 4) SectorFourFrames += frames.Count;
        Debug.Log(FormattableString.Invariant($"[DemoFrames] run={runId} sector={sector} boss={phase} size={width}x{height} n={frames.Count} seconds={frames.Seconds:F3} fps={frames.Count / frames.Seconds:F1} p95CeilMs={frames.P95()} worstMs={frames.WorstMs:F2} over33ms={frames.Over33} clockOver33ms={peaks.WallOver33} maxUnityFrameBytes={peakAllocated} peakEnemies={frames.PeakEnemies}"));
        peaks.Report(runId, sector, phase);
        peaks.Clear();
        peakAllocated = -1;
        frames.Clear();
    }

    private void OnDestroy()
    {
        if (allocatedInFrame.Valid) allocatedInFrame.Dispose();
        Flush();
    }
}
#endif
