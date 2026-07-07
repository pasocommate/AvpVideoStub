using UnityEngine;
using UnityEngine.Video;

namespace AvpVideoStub
{
    public enum StubPlaybackMode
    {
        AudioClip,
        VideoClip
    }

    /// <summary>
    /// VRCAVProVideoPlayer と同じ GameObject に配置し、スタブの動作を設定する。
    /// また、VRCAVProVideoPlayer 以外の GameObject に置くと、
    /// 自動付与時のテンプレート設定として扱える。
    /// Play モード開始時に AvpStubInitializer がこの設定を読み取り、
    /// IAVProVideoPlayerInternal のスタブ実装を VRCAVProVideoPlayer に注入する。
    /// </summary>
    [DisallowMultipleComponent]
    public class AvpVideoStubConfig : MonoBehaviour
    {
        [Header("Playback Mode")]
        [Tooltip("AudioClip: 音声のみ再生（オプションでスライドショー）\nVideoClip: ローカル動画ファイル再生")]
        public StubPlaybackMode playbackMode = StubPlaybackMode.AudioClip;

        [Header("Audio Mode")]
        [Tooltip("ループ再生する音声クリップ")]
        public AudioClip audioClip;

        [Tooltip("スライドショー用の画像（空なら映像なし、1枚なら静止画、複数なら順番に切替）")]
        public Texture2D[] slideImages;

        [Tooltip("スライド切替間隔（秒）")]
        [Range(0.5f, 60f)]
        public float slideInterval = 5.0f;

        [Tooltip("AudioClip + スライドショー時に画像を上下反転して出力する")]
        public bool flipSlidesVertically = false;

        [Header("Video Mode")]
        [Tooltip("ループ再生する動画クリップ (mp4 等)")]
        public VideoClip videoClip;

        [Tooltip("VideoClip モード時に映像を上下反転して出力する")]
        public bool flipVideoVertically = false;

        [Header("Latency Simulation")]
        [Tooltip("OnVideoReady までの最小遅延（秒）")]
        [Range(0.1f, 10f)]
        public float minLoadLatency = 0.5f;

        [Tooltip("OnVideoReady までの最大遅延（秒）")]
        [Range(0.1f, 10f)]
        public float maxLoadLatency = 3.0f;

        [Header("Playback Realism")]
        [Tooltip("OnVideoStart 後に GetTime() が 0 のまま据え置かれる挙動を再現する")]
        public bool simulateStartupTimeFreeze = true;

        [Tooltip("GetTime() が 0 のまま据え置かれる最小時間（秒）")]
        [Range(0f, 5f)]
        public float startupTimeFreezeMinSec = 1.0f;

        [Tooltip("GetTime() が 0 のまま据え置かれる最大時間（秒）")]
        [Range(0f, 5f)]
        public float startupTimeFreezeMaxSec = 2.0f;

        [Tooltip("GetTime() を毎フレームではなく一定フレーム単位で更新する")]
        public bool simulateGetTimeFrameQuantization = true;

        [Tooltip("GetTime() の更新フレーム間隔（例: 4 なら 4 フレームごとに更新）")]
        [Range(1, 12)]
        public int getTimeQuantizeFrameStep = 4;

        [Header("Network Instability")]
        [Tooltip("ネットワーク不安定シミュレーションを有効化")]
        public bool enableInstability;

        [Tooltip("ストール平均間隔（秒）。指数分布でランダム化される")]
        [Range(5f, 120f)]
        public float meanTimeBetweenStalls = 30f;

        [Tooltip("ストール持続時間の範囲（秒）[min, max]")]
        public Vector2 stallDurationRange = new Vector2(0.02f, 0.1f);

        [Tooltip("ストールがエラー (OnVideoError) に変わる確率 [0-1]")]
        [Range(0f, 1f)]
        public float errorProbability = 0f;

        // ---- Runtime state (Inspector 表示・Editor スクリプトからのアクセス用) ----

        [HideInInspector] public string runtimeState = "Idle";
        [HideInInspector] public float runtimeTime;
        [HideInInspector] public int runtimeStallCount;
        [HideInInspector] public int runtimeErrorCount;
        [HideInInspector] public bool runtimeMuted;

        // ---- Internal reference (AvpStubInternal が設定) ----

        internal AvpStubInternal stubInternal;

        internal void CopySettingsFrom(AvpVideoStubConfig source)
        {
            if (source == null || ReferenceEquals(this, source))
                return;

            playbackMode = source.playbackMode;
            audioClip = source.audioClip;
            slideImages = source.slideImages;
            slideInterval = source.slideInterval;
            flipSlidesVertically = source.flipSlidesVertically;
            videoClip = source.videoClip;
            flipVideoVertically = source.flipVideoVertically;
            minLoadLatency = source.minLoadLatency;
            maxLoadLatency = source.maxLoadLatency;
            simulateStartupTimeFreeze = source.simulateStartupTimeFreeze;
            startupTimeFreezeMinSec = source.startupTimeFreezeMinSec;
            startupTimeFreezeMaxSec = source.startupTimeFreezeMaxSec;
            simulateGetTimeFrameQuantization = source.simulateGetTimeFrameQuantization;
            getTimeQuantizeFrameStep = source.getTimeQuantizeFrameStep;
            enableInstability = source.enableInstability;
            meanTimeBetweenStalls = source.meanTimeBetweenStalls;
            stallDurationRange = source.stallDurationRange;
            errorProbability = source.errorProbability;

            runtimeState = "Idle";
            runtimeTime = 0f;
            runtimeStallCount = 0;
            runtimeErrorCount = 0;
            runtimeMuted = false;
            stubInternal = null;
        }

        // ---- Public API for Editor buttons ----

        public void ForceStall()
        {
            if (stubInternal != null)
                stubInternal.ForceStall();
        }

        public void ForceError()
        {
            if (stubInternal != null)
                stubInternal.ForceError();
        }

        public void ForceReload()
        {
            if (stubInternal != null)
                stubInternal.ForceReload();
        }

        public void SetMute(bool muted)
        {
            if (stubInternal != null)
                stubInternal.SetMute(muted);
        }
    }
}
