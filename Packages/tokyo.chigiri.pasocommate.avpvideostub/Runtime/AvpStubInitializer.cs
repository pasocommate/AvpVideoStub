using System.Reflection;
using UnityEngine;
using VRC.SDK3.Video.Components.AVPro;

namespace AvpVideoStub
{
    /// <summary>
    /// Play モード開始時に VRCAVProVideoPlayer.Initialize フックを登録し、
    /// 必要に応じて AvpVideoStubConfig を自動付与した上でスタブ実装を注入する。
    /// </summary>
    internal static class AvpStubInitializer
    {
        private const string LOG_PREFIX = "[<color=#4EC9B0>AvpVideoStub</color>] ";
        private static AvpVideoStubConfig _templateConfig;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Initialize()
        {
            if (!Application.isEditor)
                return;

            var configs = Object.FindObjectsByType<AvpVideoStubConfig>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            _templateConfig = FindTemplateConfig(configs);

            AutoAttachConfigsFromTemplate(_templateConfig);

            // シーン内に AvpVideoStubConfig が1つもなければスタブは不要
            if (Object.FindObjectsByType<AvpVideoStubConfig>(
                    FindObjectsInactive.Include, FindObjectsSortMode.None).Length == 0)
                return;

            Debug.Log($"{LOG_PREFIX}Registering VRCAVProVideoPlayer.Initialize hook");

            VRCAVProVideoPlayer.Initialize = player =>
            {
                var config = EnsureConfigOnPlayer(player);
                if (config == null)
                    return null;

                Debug.Log($"{LOG_PREFIX}Injecting stub into '{player.gameObject.name}' (mode: {config.playbackMode})");
                return new AvpStubInternal(player, config);
            };

            VRCAVProVideoScreen.Initialize = screen =>
            {
                var player = GetScreenVideoPlayer(screen);
                if (player == null)
                    return;

                var config = EnsureConfigOnPlayer(player);
                config?.stubInternal?.RegisterScreen(screen);
            };
        }

        private static VRCAVProVideoPlayer GetScreenVideoPlayer(VRCAVProVideoScreen screen)
        {
            if (screen == null)
                return null;

            FieldInfo videoPlayerField = typeof(VRCAVProVideoScreen)
                .GetField("videoPlayer", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

            return videoPlayerField?.GetValue(screen) as VRCAVProVideoPlayer;
        }

        private static AvpVideoStubConfig FindTemplateConfig(AvpVideoStubConfig[] configs)
        {
            AvpVideoStubConfig fallback = null;

            for (var i = 0; i < configs.Length; i++)
            {
                var config = configs[i];
                if (config == null)
                    continue;
                if (config.GetComponent<VRCAVProVideoPlayer>() != null)
                    continue;

                if (config.gameObject.CompareTag("EditorOnly"))
                    return config;

                if (fallback == null)
                    fallback = config;
            }

            return fallback;
        }

        private static void AutoAttachConfigsFromTemplate(AvpVideoStubConfig templateConfig)
        {
            if (templateConfig == null)
                return;

            var players = Object.FindObjectsByType<VRCAVProVideoPlayer>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            var attachedCount = 0;

            for (var i = 0; i < players.Length; i++)
            {
                var player = players[i];
                if (player == null)
                    continue;
                if (player.GetComponent<AvpVideoStubConfig>() != null)
                    continue;

                var config = player.gameObject.AddComponent<AvpVideoStubConfig>();
                config.CopySettingsFrom(templateConfig);
                attachedCount++;
            }

            if (attachedCount > 0)
                Debug.Log($"{LOG_PREFIX}Auto attached AvpVideoStubConfig to {attachedCount} VRCAVProVideoPlayer(s)");
        }

        private static AvpVideoStubConfig EnsureConfigOnPlayer(VRCAVProVideoPlayer player)
        {
            if (player == null)
            {
                Debug.LogWarning($"{LOG_PREFIX}Initialize callback received null player");
                return null;
            }

            var config = player.GetComponent<AvpVideoStubConfig>();
            if (config != null)
                return config;

            config = player.gameObject.AddComponent<AvpVideoStubConfig>();
            config.CopySettingsFrom(_templateConfig);
            Debug.Log($"{LOG_PREFIX}Attached AvpVideoStubConfig to '{player.gameObject.name}'");
            return config;
        }
    }
}
