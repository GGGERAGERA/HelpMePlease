using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.SceneManagement;

public sealed class AudioLoopHandle
{
    private AudioService owner;
    private readonly int slotIndex;
    private readonly int generation;

    internal AudioLoopHandle(AudioService owner, int slotIndex, int generation)
    {
        this.owner = owner;
        this.slotIndex = slotIndex;
        this.generation = generation;
    }

    public bool IsPlaying =>
        owner != null && owner.IsLoopPlaying(slotIndex, generation);

    public void Stop()
    {
        if (owner == null)
            return;

        AudioService service = owner;
        owner = null;
        service.StopLoop(slotIndex, generation);
    }

    public void SetIntensity(float intensity)
    {
        owner?.SetLoopIntensity(slotIndex, generation, intensity);
    }

    internal void Invalidate()
    {
        owner = null;
    }
}

public sealed partial class AudioService : MonoBehaviour
{
    private sealed class PoolSlot
    {
        public AudioSource Source;
        public AudioCueId CueId;
        public AudioCueDefinition Definition;
        public Transform FollowTarget;
        public AudioLoopHandle Handle;
        public int Generation;
        public bool ManagedLoop;
        public bool HasFollowTarget;
    }

    public static AudioService Instance { get; private set; }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
    public event System.Action<AudioCueId> DebugCuePlayed;
#endif

    [Header("Configuration")]
    [SerializeField] private AudioCatalog catalog;
    [SerializeField, Min(4)] private int sfxPoolSize = 20;

    [Header("Optional Mixer Groups")]
    [SerializeField] private AudioMixerGroup musicMixerGroup;
    [SerializeField] private AudioMixerGroup sfxMixerGroup;
    [SerializeField] private AudioMixerGroup uiMixerGroup;
    [SerializeField] private AudioMixerGroup ambienceMixerGroup;

    [Header("Category Volumes")]
    [SerializeField, Range(0f, 1f)] private float musicVolume = 1f;
    [SerializeField, Range(0f, 1f)] private float sfxVolume = 1f;
    [SerializeField, Range(0f, 1f)] private float uiVolume = 1f;
    [SerializeField, Range(0f, 1f)] private float ambienceVolume = 1f;

    private readonly List<PoolSlot> pool = new();
    private readonly Dictionary<AudioCueId, float> lastPlayTimes = new();

    private AudioSource[] musicSources;
    private AudioSource ambienceSource;
    private int currentMusicSourceIndex;
    private AudioCueId currentMusicCue;
    private AudioCueId currentAmbienceCue;
    private Coroutine musicFadeRoutine;

    private void Awake() => InitializeAuthored();

    public void InitializeAuthored()
    {
        if (Instance == this)
            return;

        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        if (catalog == null)
            throw new System.InvalidOperationException("AudioService requires an assigned catalog in the scene composition.");

        AudioSettingsService settings = GetComponent<AudioSettingsService>();
        if (settings == null)
            throw new System.InvalidOperationException("AudioService requires a configured AudioSettingsService on the same GameObject.");

        Instance = this;
        DontDestroyOnLoad(gameObject);

        settings.InitializeAuthored();
        CreateFixedSources();
    }

    private void Update()
    {
        UpdateDebugAudioPanel();
        if (Time.timeScale <= 0f) StopAllManagedLoops();
        RefreshPool();

        for (int i = 0; i < pool.Count; i++)
        {
            PoolSlot slot = pool[i];

            if (slot.ManagedLoop && slot.HasFollowTarget &&
                (slot.FollowTarget == null || !slot.FollowTarget.gameObject.activeInHierarchy))
            {
                slot.Source.Stop();
                ClearSlot(slot);
                continue;
            }

            if (slot.CueId == AudioCueId.None || slot.FollowTarget == null)
                continue;

            slot.Source.transform.position = slot.FollowTarget.position;
        }
    }

    private void OnDestroy()
    {
        if (Instance != this)
            return;

        StopAllManagedLoops();
        Instance = null;
    }

    private void OnEnable() => SceneManager.sceneLoaded += HandleSceneLoaded;
    private void OnDisable()
    {
        DisableDebugAudioPanel();
        SceneManager.sceneLoaded -= HandleSceneLoaded;
        StopAllManagedLoops();
    }
    private void HandleSceneLoaded(Scene scene, LoadSceneMode mode) => StopAllManagedLoops();

    public bool Play(AudioCueId cueId, [CallerMemberName] string caller = "",
        [CallerFilePath] string callerFile = "", [CallerLineNumber] int callerLine = 0)
    {
        return PlayInternal(cueId, transform.position, false, caller, callerFile, callerLine);
    }

    public bool PlayAt(AudioCueId cueId, Vector3 position, [CallerMemberName] string caller = "",
        [CallerFilePath] string callerFile = "", [CallerLineNumber] int callerLine = 0)
    {
        return PlayInternal(cueId, position, true, caller, callerFile, callerLine);
    }

    public AudioLoopHandle StartLoop(
        AudioCueId cueId,
        Transform followTarget = null,
        Vector3? position = null,
        [CallerMemberName] string caller = "", [CallerFilePath] string callerFile = "",
        [CallerLineNumber] int callerLine = 0
    )
    {
        if (Time.timeScale <= 0f) return null;
        if (!TryPreparePlayback(cueId, out AudioCueDefinition definition, out AudioClip clip))
            return null;

        if (!definition.Loop)
            return null;

        PoolSlot slot = AcquireSlot(definition);

        if (slot == null)
            return null;

        Vector3 sourcePosition = followTarget != null
            ? followTarget.position
            : position ?? transform.position;

        ConfigureSource(slot.Source, definition, sourcePosition, followTarget != null || position.HasValue);
        slot.Source.clip = clip;
        slot.Source.loop = true;

        slot.CueId = cueId;
        slot.Definition = definition;
        slot.FollowTarget = followTarget;
        slot.HasFollowTarget = followTarget != null;
        slot.ManagedLoop = true;
        slot.Generation++;
        slot.Handle = new AudioLoopHandle(this, pool.IndexOf(slot), slot.Generation);

        slot.Source.Play();
        MarkPlayed(cueId);
        RecordDebugPlayback(cueId, clip, definition.Category,
            followTarget != null || position.HasValue ? sourcePosition : null,
            caller, callerFile, callerLine, followTarget != null ? followTarget.name : null);
        return slot.Handle;
    }

    public bool PlayMusic(AudioCueId cueId, [CallerMemberName] string caller = "",
        [CallerFilePath] string callerFile = "", [CallerLineNumber] int callerLine = 0)
    {
        if (currentMusicCue == cueId &&
            musicSources != null &&
            musicSources[currentMusicSourceIndex].isPlaying)
        {
            return true;
        }

        if (!TryGetPlayableCue(cueId, AudioCategory.Music, out AudioCueDefinition definition, out AudioClip clip))
            return false;

        int nextIndex = currentMusicSourceIndex == 0 ? 1 : 0;
        AudioSource previous = musicSources[currentMusicSourceIndex];
        AudioSource next = musicSources[nextIndex];

        if (musicFadeRoutine != null)
            StopCoroutine(musicFadeRoutine);

        next.Stop();
        ConfigureDedicatedSource(next, definition);
        next.clip = clip;
        next.loop = definition.Loop;
        next.volume = 0f;
        next.Play();

        currentMusicCue = cueId;
        currentMusicSourceIndex = nextIndex;
        musicFadeRoutine = StartCoroutine(
            CrossfadeMusic(previous, next, definition.Volume * GetCategoryVolume(AudioCategory.Music), definition.FadeInDuration)
        );
        RecordDebugPlayback(cueId, clip, definition.Category, null, caller, callerFile, callerLine, null);

        return true;
    }

    public bool PlayAmbience(AudioCueId cueId, [CallerMemberName] string caller = "",
        [CallerFilePath] string callerFile = "", [CallerLineNumber] int callerLine = 0)
    {
        if (currentAmbienceCue == cueId && ambienceSource != null && ambienceSource.isPlaying)
            return true;

        if (!TryGetPlayableCue(cueId, AudioCategory.Ambience, out AudioCueDefinition definition, out AudioClip clip))
            return false;

        ambienceSource.Stop();
        ConfigureDedicatedSource(ambienceSource, definition);
        ambienceSource.clip = clip;
        ambienceSource.loop = definition.Loop;
        ambienceSource.volume = definition.Volume * GetCategoryVolume(AudioCategory.Ambience);
        ambienceSource.Play();
        currentAmbienceCue = cueId;
        RecordDebugPlayback(cueId, clip, definition.Category, null, caller, callerFile, callerLine, null);
        return true;
    }

    public void StopMusic()
    {
        if (musicFadeRoutine != null) StopCoroutine(musicFadeRoutine);
        musicFadeRoutine = null;
        currentMusicCue = AudioCueId.None;
        foreach (AudioSource source in musicSources) source.Stop();
    }

    public void StopAmbience()
    {
        currentAmbienceCue = AudioCueId.None;

        if (ambienceSource != null)
            ambienceSource.Stop();
    }

    public void SetCategoryVolume(AudioCategory category, float volume)
    {
        volume = Mathf.Clamp01(volume);

        switch (category)
        {
            case AudioCategory.Music:
                musicVolume = volume;
                break;
            case AudioCategory.SFX:
                sfxVolume = volume;
                break;
            case AudioCategory.UI:
                uiVolume = volume;
                break;
            case AudioCategory.Ambience:
                ambienceVolume = volume;
                break;
        }

        RefreshActiveVolumes();
    }

    public void RouteExternalSource(
        AudioSource source,
        AudioCategory category
    )
    {
        if (source == null)
            return;

        source.outputAudioMixerGroup = GetMixerGroup(category);
    }

    public bool PlayExternalOneShot(
        AudioClip clip,
        Vector3 position,
        float volume,
        AudioCategory category,
        float spatialBlend = 0f,
        [CallerMemberName] string caller = "", [CallerFilePath] string callerFile = "",
        [CallerLineNumber] int callerLine = 0
    )
    {
        if (clip == null)
            return false;

        GameObject sourceObject = new($"[OneShot] {clip.name}");
        sourceObject.transform.SetParent(transform, false);
        sourceObject.transform.position = position;

        AudioSource source = sourceObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.dopplerLevel = 0f;
        source.spatialBlend = Mathf.Clamp01(spatialBlend);
        source.volume =
            Mathf.Clamp01(volume) * GetCategoryVolume(category);
        RouteExternalSource(source, category);
        source.clip = clip;
        source.Play();
        RecordDebugPlayback(AudioCueId.None, clip, category, position, caller, callerFile, callerLine, null);

        Destroy(sourceObject, Mathf.Max(0.1f, clip.length + 0.1f));
        return true;
    }

    internal bool IsLoopPlaying(int slotIndex, int generation)
    {
        if (slotIndex < 0 || slotIndex >= pool.Count)
            return false;

        PoolSlot slot = pool[slotIndex];
        return slot.ManagedLoop &&
               slot.Generation == generation &&
               slot.Source != null &&
               slot.Source.isPlaying;
    }

    internal void StopLoop(int slotIndex, int generation)
    {
        if (slotIndex < 0 || slotIndex >= pool.Count)
            return;

        PoolSlot slot = pool[slotIndex];

        if (!slot.ManagedLoop || slot.Generation != generation)
            return;

        slot.Source.Stop();
        ClearSlot(slot);
    }

    internal void SetLoopIntensity(int slotIndex, int generation, float intensity)
    {
        if (!IsLoopPlaying(slotIndex, generation)) return;
        PoolSlot slot = pool[slotIndex];
        float t = Mathf.Clamp01(intensity);
        slot.Source.volume = slot.Definition.Volume * GetCategoryVolume(slot.Definition.Category) * Mathf.Lerp(.55f, 1f, t);
        slot.Source.pitch = Mathf.Lerp(.9f, 1.12f, t);
    }

    internal bool PlayWeaponShot(AudioCueId cueId, Vector3 point, int grade,
        [CallerMemberName] string caller = "", [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        float pitch = grade >= 3 ? .84f : grade == 2 ? .92f : 1f;
        return PlayInternal(cueId, point, true, caller, file, line, pitch);
    }

    private bool PlayInternal(AudioCueId cueId, Vector3 position, bool positional,
        string caller, string callerFile, int callerLine, float pitchScale = 1f)
    {
        if (!TryPreparePlayback(cueId, out AudioCueDefinition definition, out AudioClip clip))
            return false;

        if (definition.Loop)
            return false;

        PoolSlot slot = AcquireSlot(definition);

        if (slot == null)
            return false;

        ConfigureSource(slot.Source, definition, position, positional);
        // ConfigureSource restores the authored pitch range on each use of a pool slot.
        slot.Source.pitch *= pitchScale;
        slot.Source.clip = clip;
        slot.Source.loop = false;

        slot.CueId = cueId;
        slot.Definition = definition;
        slot.FollowTarget = null;
        slot.ManagedLoop = false;
        slot.Handle = null;

        slot.Source.Play();
        MarkPlayed(cueId);
        RecordDebugPlayback(cueId, clip, definition.Category, positional ? position : null,
            caller, callerFile, callerLine, null);
        return true;
    }

    // Direct AudioSource owners retain playback/lifecycle ownership. This notification is compiled out of release callers.
    [System.Diagnostics.Conditional("UNITY_EDITOR"), System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
    public void DebugRecordExternalPlayback(AudioClip clip, AudioCategory category,
        Vector3? position = null, Object context = null,
        [CallerMemberName] string caller = "", [CallerFilePath] string callerFile = "",
        [CallerLineNumber] int callerLine = 0)
    {
        if (clip != null)
            RecordDebugPlayback(AudioCueId.None, clip, category, position, caller, callerFile, callerLine,
                context != null ? context.name : null);
    }

    partial void UpdateDebugAudioPanel();
    partial void DisableDebugAudioPanel();
    partial void RecordDebugPlayback(AudioCueId cueId, AudioClip clip, AudioCategory category,
        Vector3? position, string caller, string callerFile, int callerLine, string sourceObject);

    private bool TryPreparePlayback(
        AudioCueId cueId,
        out AudioCueDefinition definition,
        out AudioClip clip
    )
    {
        definition = null;
        clip = null;

        if (catalog == null || !catalog.TryGet(cueId, out definition))
            return false;

        if (!definition.TryGetRandomClip(out clip))
            return false;

        if (lastPlayTimes.TryGetValue(cueId, out float lastTime) &&
            Time.unscaledTime < lastTime + definition.Cooldown)
        {
            return false;
        }

        return CountActive(cueId) < definition.MaxSimultaneous;
    }

    private bool TryGetPlayableCue(
        AudioCueId cueId,
        AudioCategory expectedCategory,
        out AudioCueDefinition definition,
        out AudioClip clip
    )
    {
        definition = null;
        clip = null;

        return catalog != null &&
               catalog.TryGet(cueId, out definition) &&
               definition.Category == expectedCategory &&
               definition.TryGetRandomClip(out clip);
    }

    private PoolSlot AcquireSlot(AudioCueDefinition definition)
    {
        RefreshPool();

        for (int i = 0; i < pool.Count; i++)
        {
            if (pool[i].CueId == AudioCueId.None)
                return pool[i];
        }

        PoolSlot victim = null;
        foreach (PoolSlot candidate in pool)
        {
            if (candidate.Definition == null || candidate.Definition.Priority >= definition.Priority)
                continue;
            if (victim == null || candidate.Definition.Priority < victim.Definition.Priority)
                victim = candidate;
        }
        if (victim == null) return null;
        victim.Source.Stop();
        ClearSlot(victim);
        return victim;
    }

    private int CountActive(AudioCueId cueId)
    {
        RefreshPool();
        int count = 0;

        for (int i = 0; i < pool.Count; i++)
        {
            if (pool[i].CueId == cueId)
                count++;
        }

        return count;
    }

    private void CreateFixedSources()
    {
        musicSources = new[]
        {
            CreateSource("Music A"),
            CreateSource("Music B")
        };

        ambienceSource = CreateSource("Ambience");

        for (int i = 0; i < Mathf.Max(4, sfxPoolSize); i++)
        {
            pool.Add(new PoolSlot
            {
                Source = CreateSource($"SFX {i + 1:00}"),
                CueId = AudioCueId.None
            });
        }
    }

    private AudioSource CreateSource(string sourceName)
    {
        GameObject child = new(sourceName);
        child.transform.SetParent(transform, false);

        AudioSource source = child.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.dopplerLevel = 0f;
        return source;
    }

    private void ConfigureSource(
        AudioSource source,
        AudioCueDefinition definition,
        Vector3 position,
        bool positional
    )
    {
        source.transform.position = position;
        source.outputAudioMixerGroup = GetMixerGroup(definition.Category);
        source.volume = definition.Volume * GetCategoryVolume(definition.Category);
        source.pitch = AudioCueDefinition.RandomPitch(definition.PitchMin, definition.PitchMax);
        source.priority = 128 - definition.Priority;
        source.spatialBlend = positional ? definition.SpatialBlend : 0f;
        source.playOnAwake = false;
    }

    private void ConfigureDedicatedSource(AudioSource source, AudioCueDefinition definition)
    {
        source.outputAudioMixerGroup = GetMixerGroup(definition.Category);
        source.pitch = AudioCueDefinition.RandomPitch(definition.PitchMin, definition.PitchMax);
        source.spatialBlend = 0f;
        source.playOnAwake = false;
    }

    private IEnumerator CrossfadeMusic(
        AudioSource previous,
        AudioSource next,
        float targetVolume,
        float duration
    )
    {
        float previousStartVolume = previous != null ? previous.volume : 0f;

        if (duration <= 0f)
        {
            if (previous != null)
                previous.Stop();

            next.volume = targetVolume;
            musicFadeRoutine = null;
            yield break;
        }

        float elapsed = 0f;

        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / duration);

            if (previous != null)
                previous.volume = Mathf.Lerp(previousStartVolume, 0f, t);

            next.volume = Mathf.Lerp(0f, targetVolume, t);
            yield return null;
        }

        if (previous != null)
            previous.Stop();

        next.volume = targetVolume;
        musicFadeRoutine = null;
    }

    private void RefreshPool()
    {
        for (int i = 0; i < pool.Count; i++)
        {
            PoolSlot slot = pool[i];

            if (slot.CueId != AudioCueId.None && !slot.Source.isPlaying)
                ClearSlot(slot);
        }
    }

    private void ClearSlot(PoolSlot slot)
    {
        slot.Handle?.Invalidate();
        slot.Handle = null;
        slot.CueId = AudioCueId.None;
        slot.Definition = null;
        slot.FollowTarget = null;
        slot.ManagedLoop = false;
        slot.HasFollowTarget = false;
        slot.Source.clip = null;
        slot.Source.loop = false;
    }

    public void StopAllManagedLoops()
    {
        for (int i = 0; i < pool.Count; i++)
        {
            PoolSlot slot = pool[i];

            if (!slot.ManagedLoop)
                continue;

            slot.Source.Stop();
            ClearSlot(slot);
        }
    }

    private void RefreshActiveVolumes()
    {
        for (int i = 0; i < pool.Count; i++)
        {
            PoolSlot slot = pool[i];

            if (slot.Definition != null)
            {
                slot.Source.volume =
                    slot.Definition.Volume * GetCategoryVolume(slot.Definition.Category);
            }
        }

        if (catalog != null &&
            catalog.TryGet(currentMusicCue, out AudioCueDefinition musicDefinition))
        {
            musicSources[currentMusicSourceIndex].volume =
                musicDefinition.Volume * GetCategoryVolume(AudioCategory.Music);
        }

        if (catalog != null &&
            catalog.TryGet(currentAmbienceCue, out AudioCueDefinition ambienceDefinition))
        {
            ambienceSource.volume =
                ambienceDefinition.Volume * GetCategoryVolume(AudioCategory.Ambience);
        }
    }

    private float GetCategoryVolume(AudioCategory category)
    {
        return category switch
        {
            AudioCategory.Music => musicVolume,
            AudioCategory.UI => uiVolume,
            AudioCategory.Ambience => ambienceVolume,
            _ => sfxVolume
        };
    }

    private AudioMixerGroup GetMixerGroup(AudioCategory category)
    {
        return category switch
        {
            AudioCategory.Music => musicMixerGroup,
            AudioCategory.UI => uiMixerGroup,
            AudioCategory.Ambience => ambienceMixerGroup,
            _ => sfxMixerGroup
        };
    }

    internal void ConfigureMixerGroups(
        AudioMixerGroup music,
        AudioMixerGroup sfx,
        AudioMixerGroup ui,
        AudioMixerGroup ambience
    )
    {
        musicMixerGroup = music;
        sfxMixerGroup = sfx;
        uiMixerGroup = ui;
        ambienceMixerGroup = ambience;

        if (musicSources != null)
        {
            for (int i = 0; i < musicSources.Length; i++)
            {
                if (musicSources[i] != null)
                    musicSources[i].outputAudioMixerGroup = musicMixerGroup;
            }
        }

        if (ambienceSource != null)
            ambienceSource.outputAudioMixerGroup = ambienceMixerGroup;

        for (int i = 0; i < pool.Count; i++)
        {
            PoolSlot slot = pool[i];

            if (slot.Source != null && slot.Definition != null)
                slot.Source.outputAudioMixerGroup = GetMixerGroup(slot.Definition.Category);
        }
    }

    private void MarkPlayed(AudioCueId cueId)
    {
        lastPlayTimes[cueId] = Time.unscaledTime;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        DebugCuePlayed?.Invoke(cueId);
#endif
    }

#if UNITY_EDITOR
    private void OnValidate()
    {
        sfxPoolSize = Mathf.Max(4, sfxPoolSize);
    }
#endif
}
