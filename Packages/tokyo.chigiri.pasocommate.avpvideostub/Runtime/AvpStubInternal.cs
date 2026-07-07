using System;
using System.Collections;
using System.Reflection;
using UnityEngine;
using UnityEngine.Video;
using VRC.SDK3.Components.Video;
using VRC.SDK3.Video.Components.AVPro;
using VRC.SDK3.Video.Interfaces.AVPro;
using VRC.SDKBase;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace AvpVideoStub
{
    /// <summary>
    /// IAVProVideoPlayerInternal のスタブ実装。
    /// VRCAVProVideoPlayer.Initialize フックを通じて注入され、
    /// 実際のネットワーク接続なしに AudioClip または VideoClip を再生する。
    /// </summary>
    public class AvpStubInternal : IAVProVideoPlayerInternal
    {
        private const string LOG_PREFIX = "[<color=#4EC9B0>AvpVideoStub</color>] ";
        private const double STREAM_EPSILON = 0.0001d;

        private enum StubState
        {
            Idle,
            Loading,
            Ready,
            Playing,
            Paused,
            Stalled
        }

        private readonly VRCAVProVideoPlayer _playerProxy;
        private readonly AvpVideoStubConfig _config;

        // Playback
        private AudioSource _audioSource;
        private VideoPlayer _videoPlayer;
        private RenderTexture _renderTexture;
        private StubState _state = StubState.Idle;
        private bool _autoplayAfterLoad;
        private bool _hasRequestedPlayback;
        private float _loadEndTime;

        // Slideshow
        private int _currentSlideIndex = -1;
        private Material _screenMaterial;
        private Renderer _outputRenderer;
        private Texture _originalTexture;

        // Stream clock (ClientSim 起動基準)
        private static bool s_clientSimClockInitialized;
        private static double s_clientSimStartRealtime;
        private double _streamElapsed;
        private double _playbackTimeOffset;
        private double _playbackInstabilityDelay;
        private double _playbackPauseDelay;
        private double _playbackStartElapsed;
        private double _playbackStartupHoldDelay;
        private double _lastRealtimeSample;
        private bool _streamClockInitialized;
        private bool _playbackStarted;
        private bool _streamStalled;
        private bool _pendingStartAfterStall;
        private double _nextStallTime;
        private double _stallEndTime;
        private float _quantizedUdonTime;
        private int _lastQuantizedFrame = -1;

        // Loop tracking
        private bool _loop = true;
        private long _lastLoopCycle = long.MinValue;

        // Mute
        private bool _muted;

        public AvpStubInternal(VRCAVProVideoPlayer proxy, AvpVideoStubConfig config)
        {
            _playerProxy = proxy;
            _config = config;

            if (_config != null)
            {
                _config.stubInternal = this;
                SetupPlayback();
            }

            Debug.Log($"{LOG_PREFIX}Stub internal created for '{proxy.gameObject.name}'" +
                      (_config != null ? $" (mode: {_config.playbackMode})" : " (no config)"));

            StartAutoPlayIfNeeded();
        }

        private void SetupPlayback()
        {
            if (_config.playbackMode == StubPlaybackMode.AudioClip)
                SetupAudioMode();
            else
                SetupVideoMode();

            InitializeStreamClock();
            ResolveOutputRenderer();
            RegisterExistingScreens();
            ApplyOutputTexture(_originalTexture);

            // Subscribe to Update for timer management
            _config.StartCoroutine(UpdateLoop());
        }

        private void SetupAudioMode()
        {
            if (_config.audioClip == null)
            {
                Debug.LogWarning($"{LOG_PREFIX}AudioClip is not assigned on '{_config.gameObject.name}'");
                return;
            }

            _audioSource = FindSpeakerAudioSource();
            if (_audioSource == null)
            {
                _audioSource = _config.gameObject.GetComponent<AudioSource>();
                if (_audioSource == null)
                    _audioSource = _config.gameObject.AddComponent<AudioSource>();
            }

            _audioSource.clip = _config.audioClip;
            _audioSource.loop = true;
            _audioSource.playOnAwake = false;
        }

        private void SetupVideoMode()
        {
            if (_config.videoClip == null)
            {
                Debug.LogWarning($"{LOG_PREFIX}VideoClip is not assigned on '{_config.gameObject.name}'");
                return;
            }

            _videoPlayer = _config.gameObject.GetComponent<VideoPlayer>();
            if (_videoPlayer == null)
                _videoPlayer = _config.gameObject.AddComponent<VideoPlayer>();

            _renderTexture = new RenderTexture(1920, 1080, 0, RenderTextureFormat.ARGB32);
            _renderTexture.name = "AvpVideoStub_RT";

            _videoPlayer.source = VideoSource.VideoClip;
            _videoPlayer.clip = _config.videoClip;
            _videoPlayer.renderMode = VideoRenderMode.RenderTexture;
            _videoPlayer.targetTexture = _renderTexture;
            _videoPlayer.isLooping = true;
            _videoPlayer.playOnAwake = false;
            _videoPlayer.audioOutputMode = VideoAudioOutputMode.AudioSource;

            _audioSource = FindSpeakerAudioSource();
            if (_audioSource == null)
            {
                _audioSource = _config.gameObject.GetComponent<AudioSource>();
                if (_audioSource == null)
                    _audioSource = _config.gameObject.AddComponent<AudioSource>();
            }

            _videoPlayer.SetTargetAudioSource(0, _audioSource);
        }

        /// <summary>
        /// この VRCAVProVideoPlayer を参照している VRCAVProVideoSpeaker を探し、
        /// その GameObject 上の AudioSource を返す。
        /// </summary>
        private AudioSource FindSpeakerAudioSource()
        {
            if (_playerProxy == null)
                return null;

            var speakers = Object.FindObjectsByType<VRCAVProVideoSpeaker>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (speakers == null || speakers.Length == 0)
                return null;

            FieldInfo videoPlayerField = typeof(VRCAVProVideoSpeaker)
                .GetField("videoPlayer", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

            for (int i = 0; i < speakers.Length; i++)
            {
                var speaker = speakers[i];
                if (speaker == null) continue;

                object referencedPlayer = videoPlayerField != null
                    ? videoPlayerField.GetValue(speaker)
                    : null;

                if (!ReferenceEquals(referencedPlayer, _playerProxy)) continue;

                var source = speaker.GetComponent<AudioSource>();
                if (source != null)
                {
                    Debug.Log($"{LOG_PREFIX}Using Speaker AudioSource on '{speaker.gameObject.name}'");
                    return source;
                }
            }

            return null;
        }

        private void RegisterExistingScreens()
        {
            if (_playerProxy == null)
                return;

            var screens = Object.FindObjectsByType<VRCAVProVideoScreen>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (screens == null || screens.Length == 0)
                return;

            for (int i = 0; i < screens.Length; i++)
                RegisterScreen(screens[i]);
        }

        internal void RegisterScreen(VRCAVProVideoScreen screen)
        {
            if (screen == null || GetScreenVideoPlayer(screen) != _playerProxy)
                return;

            var renderer = screen.GetComponent<Renderer>();
            if (renderer == null)
                return;

            var material = GetScreenMaterial(renderer, GetScreenMaterialIndex(screen), GetScreenUseSharedMaterial(screen));
            if (material == null)
                return;

            _outputRenderer = renderer;
            _screenMaterial = material;

            Texture original = null;
            string textureProperty = GetScreenTextureProperty(screen);
            if (!string.IsNullOrEmpty(textureProperty) && material.HasProperty(textureProperty))
                original = material.GetTexture(textureProperty);
            _originalTexture = original != null ? original : GetFirstKnownTexture(material);

            ApplyOutputTexture(_hasRequestedPlayback ? GetCurrentOutputTexture() : _originalTexture);
            Debug.Log($"{LOG_PREFIX}Registered AVPro screen '{screen.gameObject.name}'");
        }

        private static Material GetScreenMaterial(Renderer renderer, int materialIndex, bool useSharedMaterial)
        {
            if (renderer == null)
                return null;

            var materials = useSharedMaterial ? renderer.sharedMaterials : renderer.materials;
            if (materials == null || materials.Length == 0)
                return null;

            int index = Mathf.Clamp(materialIndex, 0, materials.Length - 1);
            return materials[index];
        }

        private static VRCAVProVideoPlayer GetScreenVideoPlayer(VRCAVProVideoScreen screen)
        {
            return GetFieldValue<VRCAVProVideoPlayer>(screen, "videoPlayer");
        }

        private static int GetScreenMaterialIndex(VRCAVProVideoScreen screen)
        {
            return GetFieldValue<int>(screen, "materialIndex");
        }

        private static string GetScreenTextureProperty(VRCAVProVideoScreen screen)
        {
            string textureProperty = GetFieldValue<string>(screen, "textureProperty");
            return string.IsNullOrEmpty(textureProperty) ? "_MainTex" : textureProperty;
        }

        private static bool GetScreenUseSharedMaterial(VRCAVProVideoScreen screen)
        {
            return GetFieldValue<bool>(screen, "useSharedMaterial");
        }

        private void StartAutoPlayIfNeeded()
        {
            if (_config == null || _playerProxy == null || !GetPlayerAutoPlay(_playerProxy))
                return;

            Debug.Log($"{LOG_PREFIX}AutoPlay enabled, starting stub playback");
            PlayURL(default);
        }

        private static bool GetPlayerAutoPlay(VRCAVProVideoPlayer player)
        {
            return GetFieldValue<bool>(player, "autoPlay");
        }

        private static T GetFieldValue<T>(object target, string fieldName)
        {
            if (target == null)
                return default;

            FieldInfo field = target.GetType()
                .GetField(fieldName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (field == null)
                return default;

            object value = field.GetValue(target);
            return value is T typed ? typed : default;
        }

        // ================================================================
        // IAVProVideoPlayerInternal implementation
        // ================================================================

        public void LoadURL(VRCUrl url)
        {
            Debug.Log($"{LOG_PREFIX}LoadURL called (URL ignored, using stub source)");
            _autoplayAfterLoad = false;
            _hasRequestedPlayback = true;
            StartLoading();
        }

        public void PlayURL(VRCUrl url)
        {
            Debug.Log($"{LOG_PREFIX}PlayURL called (URL ignored, using stub source)");
            _autoplayAfterLoad = true;
            _hasRequestedPlayback = true;
            StartLoading();
        }

        public void Play()
        {
            if (_state == StubState.Stalled)
                return;

            if (_state != StubState.Ready && _state != StubState.Paused)
                return;

            bool startFromReady = _state == StubState.Ready;
            EnsurePlaybackTimelineStarted(startFromReady);
            if (startFromReady)
                ConfigureStartupTimeFreeze();

            if (IsEffectiveStreamStalled())
            {
                _state = StubState.Stalled;
                _pendingStartAfterStall = true;
                UpdateConfigState();
                return;
            }

            _state = StubState.Playing;
            _pendingStartAfterStall = false;
            UpdateConfigState();
            ApplyStreamTimeToBackend(true);
            UpdateLoopCycleAnchor();

            if (_config != null && _config.playbackMode == StubPlaybackMode.VideoClip && _videoPlayer != null)
            {
                _videoPlayer.Play();
            }
            else if (_audioSource != null)
            {
                _audioSource.Play();
            }

            _config.StartCoroutine(DelayedVideoStart());
        }

        public void Pause()
        {
            if (_state != StubState.Playing && _state != StubState.Stalled)
                return;

            _state = StubState.Paused;
            _pendingStartAfterStall = false;
            UpdateConfigState();

            if (_config != null && _config.playbackMode == StubPlaybackMode.VideoClip && _videoPlayer != null)
                _videoPlayer.Pause();
            else if (_audioSource != null)
                _audioSource.Pause();
        }

        public void Stop()
        {
            _state = StubState.Idle;
            UpdateConfigState();
            _hasRequestedPlayback = false;
            _pendingStartAfterStall = false;
            ResetPlaybackTimeline();

            if (_config != null && _config.playbackMode == StubPlaybackMode.VideoClip && _videoPlayer != null)
                _videoPlayer.Stop();
            else if (_audioSource != null)
                _audioSource.Stop();

            ApplyOutputTexture(_originalTexture);
        }

        public float GetTime()
        {
            return GetPlaybackTimeFromClock();
        }

        public void SetTime(float value)
        {
            EnsurePlaybackTimelineStarted();

            float current = GetPlaybackTimeFromClock();
            _playbackTimeOffset += value - current;

            if (_state == StubState.Playing || _state == StubState.Paused || _state == StubState.Stalled)
                ApplyStreamTimeToBackend(true);

            UpdateLoopCycleAnchor();
        }

        public float GetDuration()
        {
            return 0f;
        }

        public bool Loop
        {
            get => _loop;
            set
            {
                // ストリームスタブは常にループする。
                // プロキシから false が渡されても値を記録するだけで、
                // バックエンド側は常に loop=true を維持する。
                _loop = value;
            }
        }

        public bool IsPlaying =>
            _hasRequestedPlayback &&
            _state != StubState.Idle &&
            _state != StubState.Paused;

        public bool IsReady => _state != StubState.Idle && _state != StubState.Loading;

        public bool UseLowLatency => true;

        public int VideoWidth
        {
            get
            {
                if (_config != null && _config.playbackMode == StubPlaybackMode.VideoClip)
                {
                    if (_videoPlayer != null && _videoPlayer.texture != null)
                        return _videoPlayer.texture.width;
                    if (_renderTexture != null)
                        return _renderTexture.width;
                    if (_videoPlayer != null && _videoPlayer.clip != null)
                        return (int)_videoPlayer.clip.width;
                }

                return 0;
            }
        }

        public int VideoHeight
        {
            get
            {
                if (_config != null && _config.playbackMode == StubPlaybackMode.VideoClip)
                {
                    if (_videoPlayer != null && _videoPlayer.texture != null)
                        return _videoPlayer.texture.height;
                    if (_renderTexture != null)
                        return _renderTexture.height;
                    if (_videoPlayer != null && _videoPlayer.clip != null)
                        return (int)_videoPlayer.clip.height;
                }

                return 0;
            }
        }

        // ================================================================
        // Loading simulation
        // ================================================================

        private void StartLoading()
        {
            bool keepRequestedPlayback = _hasRequestedPlayback;
            // Stop any current playback
            if (_state == StubState.Playing || _state == StubState.Paused || _state == StubState.Stalled)
                Stop();
            _hasRequestedPlayback = keepRequestedPlayback;

            _state = StubState.Loading;
            UpdateConfigState();
            ResetPlaybackTimeline();

            float latency = _config != null
                ? Random.Range(_config.minLoadLatency, _config.maxLoadLatency)
                : 1.0f;

            _loadEndTime = Time.time + latency;

            Debug.Log($"{LOG_PREFIX}Simulating load latency: {latency:F2}s");
        }

        // ================================================================
        // Update loop (driven via coroutine on the config MonoBehaviour)
        // ================================================================

        private IEnumerator UpdateLoop()
        {
            while (_config != null)
            {
                UpdateState();
                yield return null;
            }
        }

        private void UpdateState()
        {
            if (_config == null) return;

            UpdateStreamClock();

            // Update runtime display
            _config.runtimeTime = GetPlaybackTimeFromClock();

            if (_hasRequestedPlayback &&
                _config.playbackMode == StubPlaybackMode.AudioClip &&
                _config.slideImages != null &&
                _config.slideImages.Length > 0)
            {
                UpdateSlideshow();
            }

            switch (_state)
            {
                case StubState.Loading:
                    UpdateLoading();
                    break;
                case StubState.Playing:
                    UpdatePlaying();
                    break;
                case StubState.Stalled:
                    UpdateStalled();
                    break;
            }
        }

        private void UpdateLoading()
        {
            if (Time.time >= _loadEndTime)
            {
                _state = StubState.Ready;
                UpdateConfigState();
                ApplyOutputTexture(GetCurrentOutputTexture());
                Debug.Log($"{LOG_PREFIX}Load complete, firing OnVideoReady");
                _playerProxy.OnVideoReady();

                if (_autoplayAfterLoad)
                    Play();
            }
        }

        private void UpdatePlaying()
        {
            if (_config.playbackMode == StubPlaybackMode.VideoClip)
                ApplyOutputTexture(GetCurrentOutputTexture());

            ApplyStreamTimeToBackend(false);
            UpdateLoopEvent();
        }

        private void UpdateStalled()
        {
            if (_config.playbackMode == StubPlaybackMode.VideoClip)
                ApplyOutputTexture(GetCurrentOutputTexture());
        }

        // ================================================================
        // Slideshow
        // ================================================================

        private void UpdateSlideshow()
        {
            int nextIndex = GetCurrentSlideIndex();
            if (nextIndex == _currentSlideIndex)
                return;

            _currentSlideIndex = nextIndex;
            ApplySlideTexture(_config.slideImages[_currentSlideIndex]);
        }

        private void ApplySlideTexture(Texture2D texture)
        {
            Texture outputTexture = GetSlideOutputTexture(texture);

            if (_screenMaterial != null)
                _screenMaterial.mainTexture = outputTexture;

            ApplyOutputTexture(outputTexture);
        }

        /// <summary>
        /// VRCAVProVideoScreen.Initialize フックから呼ばれ、スクリーンマテリアルを登録する。
        /// </summary>
        internal void RegisterScreenMaterial(Material material)
        {
            _screenMaterial = material;

            if (!_hasRequestedPlayback)
            {
                ApplyOutputTexture(_originalTexture);
                return;
            }

            // Apply initial slide or render texture
            if (_config.playbackMode == StubPlaybackMode.AudioClip)
            {
                if (_config.slideImages != null && _config.slideImages.Length > 0)
                {
                    _currentSlideIndex = -1;
                    UpdateSlideshow();
                }
            }
            else if (_renderTexture != null)
            {
                _screenMaterial.mainTexture = GetCurrentOutputTexture();
                ApplyTextureScaleOffset(_screenMaterial, ShouldAdvertiseVerticalFlip());
            }
        }

        private void ResolveOutputRenderer()
        {
            if (_outputRenderer != null || _playerProxy == null)
                return;

            Renderer[] renderers = _playerProxy.GetComponentsInChildren<Renderer>(true);
            if (renderers == null || renderers.Length == 0)
                return;

            Renderer fallback = null;
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null)
                    continue;

                if (renderer.gameObject.name == "TextureGrab")
                {
                    _outputRenderer = renderer;
                    return;
                }

                Material mat = renderer.sharedMaterial;
                if (mat != null && HasKnownTextureProperty(mat))
                {
                    if (_outputRenderer == null)
                        _outputRenderer = renderer;
                    if (fallback == null)
                        fallback = renderer;
                }
            }

            if (_outputRenderer == null)
                _outputRenderer = fallback;

            // 元のテクスチャを保存（停止時のフォールバック用）
            if (_outputRenderer != null)
            {
                Material mat = _outputRenderer.sharedMaterial;
                if (mat != null)
                    _originalTexture = GetFirstKnownTexture(mat);
            }
        }

        private Texture GetCurrentOutputTexture()
        {
            if (_config == null)
                return null;
            if (!_hasRequestedPlayback)
                return null;

            if (_config.playbackMode == StubPlaybackMode.VideoClip)
            {
                return GetVideoOutputTexture();
            }

            if (_config.slideImages != null && _config.slideImages.Length > 0)
                return GetSlideOutputTexture(_config.slideImages[GetCurrentSlideIndex()]);

            return Texture2D.blackTexture;
        }

        private Texture GetVideoOutputTexture()
        {
            return GetCurrentVideoSourceTexture();
        }

        private Texture GetSlideOutputTexture(Texture source)
        {
            return source;
        }

        private Texture GetCurrentVideoSourceTexture()
        {
            if (_videoPlayer != null && _videoPlayer.texture != null)
                return _videoPlayer.texture;
            return _renderTexture;
        }

        private void ApplyOutputTexture(Texture texture)
        {
            if (_outputRenderer == null)
                ResolveOutputRenderer();
            if (_outputRenderer == null)
                return;

            Material runtimeMat = _outputRenderer.material;
            if (runtimeMat == null)
                return;

            SetTextureByKnownProperties(runtimeMat, texture);
            ApplyTextureScaleOffset(runtimeMat, ShouldAdvertiseVerticalFlip());
            SetTextureByKnownProperties(_screenMaterial, texture);
            ApplyTextureScaleOffset(_screenMaterial, ShouldAdvertiseVerticalFlip());
        }

        private static readonly string[] KNOWN_TEXTURE_PROPS = {
            "_MainTex", "_EmissionMap", "_BaseMap", "_BaseColorMap", "_SourceTexture", "_VideoTex"
        };

        private static bool HasKnownTextureProperty(Material mat)
        {
            for (int i = 0; i < KNOWN_TEXTURE_PROPS.Length; i++)
                if (mat.HasProperty(KNOWN_TEXTURE_PROPS[i]))
                    return true;
            return false;
        }

        private static Texture GetFirstKnownTexture(Material mat)
        {
            for (int i = 0; i < KNOWN_TEXTURE_PROPS.Length; i++)
            {
                if (mat.HasProperty(KNOWN_TEXTURE_PROPS[i]))
                {
                    Texture tex = mat.GetTexture(KNOWN_TEXTURE_PROPS[i]);
                    if (tex != null) return tex;
                }
            }
            return null;
        }

        private static void SetTextureByKnownProperties(Material mat, Texture texture)
        {
            if (mat == null) return;

            for (int i = 0; i < KNOWN_TEXTURE_PROPS.Length; i++)
                SetTextureIfPropertyExists(mat, KNOWN_TEXTURE_PROPS[i], texture);
        }

        private static void SetTextureIfPropertyExists(Material mat, string propertyName, Texture texture)
        {
            if (mat == null || string.IsNullOrEmpty(propertyName) || !mat.HasProperty(propertyName))
                return;

            mat.SetTexture(propertyName, texture);
        }

        private bool ShouldAdvertiseVerticalFlip()
        {
            if (_config == null || !_hasRequestedPlayback)
                return false;

            if (_config.playbackMode == StubPlaybackMode.VideoClip)
                return _config.flipVideoVertically;

            return _config.flipSlidesVertically;
        }

        private static void ApplyTextureScaleOffset(Material mat, bool flipY)
        {
            if (mat == null) return;

            Vector2 scale = flipY ? new Vector2(1f, -1f) : Vector2.one;
            Vector2 offset = flipY ? new Vector2(0f, 1f) : Vector2.zero;

            for (int i = 0; i < KNOWN_TEXTURE_PROPS.Length; i++)
            {
                string propertyName = KNOWN_TEXTURE_PROPS[i];
                if (!mat.HasProperty(propertyName)) continue;

                mat.SetTextureScale(propertyName, scale);
                mat.SetTextureOffset(propertyName, offset);
            }
        }

        // ================================================================
        // Instability simulation
        // ================================================================

        private void InitializeStreamClock()
        {
            if (_streamClockInitialized)
                return;

            double now = Time.realtimeSinceStartupAsDouble;
            if (!s_clientSimClockInitialized)
            {
                s_clientSimClockInitialized = true;
                s_clientSimStartRealtime = now;
            }

            _streamElapsed = Math.Max(0d, now - s_clientSimStartRealtime);
            _playbackStartElapsed = _streamElapsed;
            _playbackInstabilityDelay = 0d;
            _playbackPauseDelay = 0d;
            _playbackTimeOffset = 0d;
            _playbackStartupHoldDelay = 0d;
            _lastRealtimeSample = now;
            _streamClockInitialized = true;
            _playbackStarted = false;
            _streamStalled = false;
            _pendingStartAfterStall = false;
            _stallEndTime = 0d;
            _lastLoopCycle = long.MinValue;
            ScheduleNextStall(now);
        }

        private void EnsurePlaybackTimelineStarted(bool forceRestart = false)
        {
            if (_playbackStarted && !forceRestart)
                return;

            if (!_streamClockInitialized)
                InitializeStreamClock();

            ResetPlaybackTimeline();
            _playbackStarted = true;
            _playbackStartElapsed = _streamElapsed;
        }

        private void ResetPlaybackTimeline()
        {
            _playbackStarted = false;
            _playbackStartElapsed = _streamElapsed;
            _playbackInstabilityDelay = 0d;
            _playbackPauseDelay = 0d;
            _playbackTimeOffset = 0d;
            _playbackStartupHoldDelay = 0d;
            _lastLoopCycle = long.MinValue;
            _quantizedUdonTime = 0f;
            _lastQuantizedFrame = -1;
        }

        private void ConfigureStartupTimeFreeze()
        {
            if (_config == null || !_config.simulateStartupTimeFreeze)
            {
                _playbackStartupHoldDelay = 0d;
                return;
            }

            float min = Mathf.Max(0f, _config.startupTimeFreezeMinSec);
            float max = Mathf.Max(min, _config.startupTimeFreezeMaxSec);
            _playbackStartupHoldDelay = Random.Range(min, max);
        }

        private void UpdateStreamClock()
        {
            if (!_streamClockInitialized)
                InitializeStreamClock();

            double now = Time.realtimeSinceStartupAsDouble;
            double delta = Math.Max(0d, now - _lastRealtimeSample);

            _streamElapsed = Math.Max(0d, now - s_clientSimStartRealtime);

            // Pause 中は再生時刻を進めない
            if (_state == StubState.Paused && _playbackStarted)
                _playbackPauseDelay += delta;

            if (_config != null && _config.enableInstability)
            {
                if (!_streamStalled && _nextStallTime <= 0d)
                    ScheduleNextStall(now);

                if (!_streamStalled && _nextStallTime > 0d && now >= _nextStallTime)
                    BeginStall(now);

                if (_streamStalled && _playbackStarted)
                    _playbackInstabilityDelay += delta;

                if (_streamStalled && now >= _stallEndTime)
                    FinishStall(now);
            }
            else
            {
                bool hadStall = _streamStalled;
                _streamStalled = false;
                _stallEndTime = 0d;
                _nextStallTime = 0d;

                if (hadStall && _state == StubState.Stalled)
                {
                    _state = StubState.Playing;
                    UpdateConfigState();

                    if (_pendingStartAfterStall && _config != null)
                        _config.StartCoroutine(DelayedVideoStart());
                }

                _pendingStartAfterStall = false;
            }

            _lastRealtimeSample = now;
        }

        private void ScheduleNextStall(double now)
        {
            if (_config == null || !_config.enableInstability)
            {
                _nextStallTime = 0d;
                return;
            }

            float random = Mathf.Clamp01(Random.value);
            random = Mathf.Min(random, 0.999999f);
            double interval = -_config.meanTimeBetweenStalls * Math.Log(1d - random);
            _nextStallTime = now + interval;
        }

        private void BeginStall(double now)
        {
            if (_streamStalled || _config == null || !_config.enableInstability)
                return;

            _streamStalled = true;
            _config.runtimeStallCount++;

            float minDuration = Mathf.Min(_config.stallDurationRange.x, _config.stallDurationRange.y);
            float maxDuration = Mathf.Max(_config.stallDurationRange.x, _config.stallDurationRange.y);
            // t^2 で小さい値に偏らせる
            float t = Random.value * Random.value;
            float duration = Mathf.Lerp(minDuration, maxDuration, t);
            _stallEndTime = now + duration;

            Debug.Log($"{LOG_PREFIX}Stall triggered (duration: {duration:F2}s)");

            if (_state == StubState.Playing)
            {
                _state = StubState.Stalled;
                _pendingStartAfterStall = false;
                UpdateConfigState();
            }
        }

        private void FinishStall(double now)
        {
            if (!_streamStalled)
                return;

            _streamStalled = false;
            _stallEndTime = 0d;
            ScheduleNextStall(now);

            if (_state != StubState.Stalled)
            {
                _pendingStartAfterStall = false;
                return;
            }

            if (Random.value < _config.errorProbability)
            {
                _config.runtimeErrorCount++;
                Debug.Log($"{LOG_PREFIX}Stall escalated to error, firing OnVideoError");
                _state = StubState.Idle;
                _hasRequestedPlayback = false;
                ResetPlaybackTimeline();
                UpdateConfigState();

                if (_audioSource != null) _audioSource.Stop();
                if (_videoPlayer != null) _videoPlayer.Stop();

                _playerProxy.OnVideoError(VideoError.PlayerError);
                _pendingStartAfterStall = false;
                return;
            }

            Debug.Log($"{LOG_PREFIX}Recovering from stall");
            _state = StubState.Playing;
            UpdateConfigState();

            if (_pendingStartAfterStall && _config != null)
                _config.StartCoroutine(DelayedVideoStart());

            _pendingStartAfterStall = false;
        }

        private bool IsEffectiveStreamStalled()
        {
            return _config != null && _config.enableInstability && _streamStalled;
        }

        // ================================================================
        // Delayed event helpers
        // ================================================================

        private IEnumerator DelayedVideoStart()
        {
            yield return null; // 1 frame delay (mimics real AVPro behavior)
            if (_state == StubState.Playing)
            {
                Debug.Log($"{LOG_PREFIX}Firing OnVideoStart");
                _playerProxy.OnVideoStart();
            }
        }

        // ================================================================
        // Force triggers (for Inspector buttons)
        // ================================================================

        public void SetMute(bool muted)
        {
            _muted = muted;
            if (_audioSource != null)
                _audioSource.mute = muted;
            if (_config != null)
                _config.runtimeMuted = muted;
        }

        public void ForceStall()
        {
            BeginStall(Time.realtimeSinceStartupAsDouble);
        }

        public void ForceError()
        {
            if (_state == StubState.Playing || _state == StubState.Stalled)
            {
                _config.runtimeErrorCount++;
                _state = StubState.Idle;
                _hasRequestedPlayback = false;
                _streamStalled = false;
                _pendingStartAfterStall = false;
                ResetPlaybackTimeline();
                UpdateConfigState();

                if (_audioSource != null) _audioSource.Stop();
                if (_videoPlayer != null) _videoPlayer.Stop();

                _playerProxy.OnVideoError(VideoError.PlayerError);
            }
        }

        public void ForceReload()
        {
            Debug.Log($"{LOG_PREFIX}Force reload triggered");
            _autoplayAfterLoad = true;
            _hasRequestedPlayback = true;
            StartLoading();
        }

        // ================================================================
        // Utilities
        // ================================================================

        private float GetPlaybackTimeFromClock()
        {
            if (!_streamClockInitialized)
                InitializeStreamClock();
            if (!_playbackStarted)
                return 0f;

            // Udon 公開値向け: 起動直後の GetTime 据え置きを再現するため
            // startup hold を差し引いた値を返す。
            double position = GetRawPlaybackPositionForUdon();
            float udonTime = (float)Math.Max(position, 0d);

            if (_config == null || !_config.simulateGetTimeFrameQuantization)
                return udonTime;

            int step = Math.Max(1, _config.getTimeQuantizeFrameStep);
            int frame = Time.frameCount;
            if (_lastQuantizedFrame < 0 || frame - _lastQuantizedFrame >= step)
            {
                _quantizedUdonTime = udonTime;
                _lastQuantizedFrame = frame;
            }

            return _quantizedUdonTime;
        }

        private float GetMediaPlaybackTimeFromClock()
        {
            if (!_streamClockInitialized)
                InitializeStreamClock();
            if (!_playbackStarted)
                return 0f;

            // 実際に聞こえる/見える内容向け: ストリーミング内容の現在時刻。
            // startup hold を差し引かず、メディアの進行をそのまま扱う。
            double position = GetRawPlaybackPositionForMedia();
            return (float)Math.Max(position, 0d);
        }

        private double GetRawPlaybackPositionForMedia()
        {
            return _streamElapsed
                - _playbackInstabilityDelay
                - _playbackPauseDelay
                + _playbackTimeOffset;
        }

        private double GetRawPlaybackPositionForUdon()
        {
            return _streamElapsed
                - _playbackStartElapsed
                - _playbackInstabilityDelay
                - _playbackPauseDelay
                - _playbackStartupHoldDelay
                + _playbackTimeOffset;
        }

        private double GetMediaDuration()
        {
            if (_config == null)
                return 0d;

            if (_config.playbackMode == StubPlaybackMode.VideoClip && _videoPlayer != null && _videoPlayer.clip != null)
                return _videoPlayer.clip.length;

            if (_audioSource != null && _audioSource.clip != null)
                return _audioSource.clip.length;

            return 0d;
        }

        private static double PositiveModulo(double value, double mod)
        {
            if (mod <= STREAM_EPSILON)
                return value;

            double remainder = value % mod;
            if (remainder < 0d)
                remainder += mod;
            return remainder;
        }

        private static int PositiveModulo(long value, int mod)
        {
            if (mod <= 0)
                return 0;

            int remainder = (int)(value % mod);
            if (remainder < 0)
                remainder += mod;
            return remainder;
        }

        private void ApplyStreamTimeToBackend(bool forceSeek)
        {
            if (_config == null)
                return;

            float target = GetMediaPlaybackTimeFromClock();

            if (_config.playbackMode == StubPlaybackMode.VideoClip && _videoPlayer != null)
            {
                double duration = GetMediaDuration();
                double wrapped = duration > STREAM_EPSILON ? PositiveModulo(target, duration) : Math.Max(target, 0d);
                double current = _videoPlayer.time;
                if (forceSeek || Math.Abs(current - wrapped) > 0.05d)
                    _videoPlayer.time = wrapped;
                return;
            }

            if (_audioSource == null || _audioSource.clip == null)
                return;

            double audioDuration = _audioSource.clip.length;
            float wrapped2 = audioDuration > STREAM_EPSILON
                ? (float)PositiveModulo(target, audioDuration)
                : Mathf.Max(target, 0f);
            float clamped = Mathf.Clamp(wrapped2, 0f, Mathf.Max(0f, _audioSource.clip.length - 0.0001f));
            if (forceSeek || Mathf.Abs(_audioSource.time - clamped) > 0.05f)
                _audioSource.time = clamped;
        }

        private void UpdateLoopCycleAnchor()
        {
            _lastLoopCycle = GetLoopCycle();
        }

        private void UpdateLoopEvent()
        {
            long currentCycle = GetLoopCycle();
            if (_lastLoopCycle != long.MinValue && currentCycle > _lastLoopCycle)
            {
                Debug.Log($"{LOG_PREFIX}Loop detected, firing OnVideoLoop");
                _playerProxy.OnVideoLoop();
            }

            _lastLoopCycle = currentCycle;
        }

        private long GetLoopCycle()
        {
            double duration = GetMediaDuration();
            if (duration <= STREAM_EPSILON)
                return 0;

            double raw = GetRawPlaybackPositionForMedia();
            return (long)Math.Floor(raw / duration);
        }

        private int GetCurrentSlideIndex()
        {
            if (_config == null || _config.slideImages == null || _config.slideImages.Length == 0)
                return 0;

            float interval = Mathf.Max(0.1f, _config.slideInterval);
            long step = (long)Math.Floor(GetMediaPlaybackTimeFromClock() / interval);
            return PositiveModulo(step, _config.slideImages.Length);
        }

        private void UpdateConfigState()
        {
            if (_config != null)
                _config.runtimeState = _state.ToString();
        }
    }
}
