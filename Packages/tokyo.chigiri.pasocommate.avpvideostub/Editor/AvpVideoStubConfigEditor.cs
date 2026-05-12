using UnityEditor;
using UnityEngine;

namespace AvpVideoStub
{
    [CustomEditor(typeof(AvpVideoStubConfig))]
    public class AvpVideoStubConfigEditor : Editor
    {
        private SerializedProperty _playbackMode;
        private SerializedProperty _audioClip;
        private SerializedProperty _slideImages;
        private SerializedProperty _slideInterval;
        private SerializedProperty _flipSlidesVertically;
        private SerializedProperty _videoClip;
        private SerializedProperty _flipVideoVertically;
        private SerializedProperty _minLoadLatency;
        private SerializedProperty _maxLoadLatency;
        private SerializedProperty _simulateStartupTimeFreeze;
        private SerializedProperty _startupTimeFreezeMinSec;
        private SerializedProperty _startupTimeFreezeMaxSec;
        private SerializedProperty _simulateGetTimeFrameQuantization;
        private SerializedProperty _getTimeQuantizeFrameStep;
        private SerializedProperty _enableInstability;
        private SerializedProperty _meanTimeBetweenStalls;
        private SerializedProperty _stallDurationRange;
        private SerializedProperty _errorProbability;

        private void OnEnable()
        {
            _playbackMode = serializedObject.FindProperty("playbackMode");
            _audioClip = serializedObject.FindProperty("audioClip");
            _slideImages = serializedObject.FindProperty("slideImages");
            _slideInterval = serializedObject.FindProperty("slideInterval");
            _flipSlidesVertically = serializedObject.FindProperty("flipSlidesVertically");
            _videoClip = serializedObject.FindProperty("videoClip");
            _flipVideoVertically = serializedObject.FindProperty("flipVideoVertically");
            _minLoadLatency = serializedObject.FindProperty("minLoadLatency");
            _maxLoadLatency = serializedObject.FindProperty("maxLoadLatency");
            _simulateStartupTimeFreeze = serializedObject.FindProperty("simulateStartupTimeFreeze");
            _startupTimeFreezeMinSec = serializedObject.FindProperty("startupTimeFreezeMinSec");
            _startupTimeFreezeMaxSec = serializedObject.FindProperty("startupTimeFreezeMaxSec");
            _simulateGetTimeFrameQuantization = serializedObject.FindProperty("simulateGetTimeFrameQuantization");
            _getTimeQuantizeFrameStep = serializedObject.FindProperty("getTimeQuantizeFrameStep");
            _enableInstability = serializedObject.FindProperty("enableInstability");
            _meanTimeBetweenStalls = serializedObject.FindProperty("meanTimeBetweenStalls");
            _stallDurationRange = serializedObject.FindProperty("stallDurationRange");
            _errorProbability = serializedObject.FindProperty("errorProbability");
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var config = (AvpVideoStubConfig)target;

            EditorGUILayout.HelpBox(
                "VRCAVProVideoPlayer のスタブ設定。\n" +
                "VRCAVProVideoPlayer と同じ GameObject に置くと個別設定。\n" +
                "VRCAVProVideoPlayer 以外 (推奨: EditorOnly オブジェクト) に1つ置くと、" +
                "Play モード開始時にシーン内の VRCAVProVideoPlayer へ同設定が自動付与されます。",
                MessageType.Info);

            EditorGUILayout.Space();

            // Playback Mode
            EditorGUILayout.PropertyField(_playbackMode);
            EditorGUILayout.Space();

            // Mode-specific fields
            var mode = (StubPlaybackMode)_playbackMode.enumValueIndex;

            if (mode == StubPlaybackMode.AudioClip)
            {
                EditorGUILayout.LabelField("Audio Mode", EditorStyles.boldLabel);
                EditorGUILayout.PropertyField(_audioClip);
                EditorGUILayout.PropertyField(_slideImages, true);
                if (config.slideImages != null && config.slideImages.Length > 0)
                {
                    EditorGUILayout.PropertyField(_slideInterval);
                    EditorGUILayout.PropertyField(_flipSlidesVertically);
                }
            }
            else
            {
                EditorGUILayout.LabelField("Video Mode", EditorStyles.boldLabel);
                EditorGUILayout.PropertyField(_videoClip);
                EditorGUILayout.PropertyField(_flipVideoVertically);
            }

            EditorGUILayout.Space();

            // Latency Simulation
            EditorGUILayout.LabelField("Latency Simulation", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(_minLoadLatency);
            EditorGUILayout.PropertyField(_maxLoadLatency);

            if (_minLoadLatency.floatValue > _maxLoadLatency.floatValue)
                _maxLoadLatency.floatValue = _minLoadLatency.floatValue;

            EditorGUILayout.Space();

            // Playback Realism
            EditorGUILayout.LabelField("Playback Realism", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(_simulateStartupTimeFreeze);
            if (_simulateStartupTimeFreeze.boolValue)
            {
                EditorGUI.indentLevel++;
                EditorGUILayout.PropertyField(_startupTimeFreezeMinSec);
                EditorGUILayout.PropertyField(_startupTimeFreezeMaxSec);
                if (_startupTimeFreezeMinSec.floatValue > _startupTimeFreezeMaxSec.floatValue)
                    _startupTimeFreezeMaxSec.floatValue = _startupTimeFreezeMinSec.floatValue;
                EditorGUI.indentLevel--;
            }
            EditorGUILayout.PropertyField(_simulateGetTimeFrameQuantization);
            if (_simulateGetTimeFrameQuantization.boolValue)
            {
                EditorGUI.indentLevel++;
                EditorGUILayout.PropertyField(_getTimeQuantizeFrameStep);
                if (_getTimeQuantizeFrameStep.intValue < 1)
                    _getTimeQuantizeFrameStep.intValue = 1;
                EditorGUI.indentLevel--;
            }

            EditorGUILayout.Space();

            // Network Instability
            EditorGUILayout.LabelField("Network Instability", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(_enableInstability);

            if (_enableInstability.boolValue)
            {
                EditorGUI.indentLevel++;
                EditorGUILayout.PropertyField(_meanTimeBetweenStalls);
                EditorGUILayout.PropertyField(_stallDurationRange);
                EditorGUILayout.PropertyField(_errorProbability);
                EditorGUI.indentLevel--;
            }

            serializedObject.ApplyModifiedProperties();

            // Runtime status (Play mode only)
            if (Application.isPlaying)
            {
                EditorGUILayout.Space();
                DrawRuntimeStatus(config);
            }
        }

        private void DrawRuntimeStatus(AvpVideoStubConfig config)
        {
            EditorGUILayout.LabelField("Runtime Status", EditorStyles.boldLabel);

            using (new EditorGUI.DisabledGroupScope(true))
            {
                EditorGUILayout.TextField("State", config.runtimeState);
                EditorGUILayout.FloatField("Playback Time", config.runtimeTime);
                EditorGUILayout.IntField("Stall Count", config.runtimeStallCount);
                EditorGUILayout.IntField("Error Count", config.runtimeErrorCount);
            }

            EditorGUI.BeginChangeCheck();
            bool muted = EditorGUILayout.Toggle("Mute", config.runtimeMuted);
            if (EditorGUI.EndChangeCheck())
                config.SetMute(muted);

            EditorGUILayout.Space();

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Force Stall"))
                    config.ForceStall();

                if (GUILayout.Button("Force Error"))
                    config.ForceError();

                if (GUILayout.Button("Force Reload"))
                    config.ForceReload();
            }

            // Force repaint during play mode for live updates
            Repaint();
        }
    }
}
