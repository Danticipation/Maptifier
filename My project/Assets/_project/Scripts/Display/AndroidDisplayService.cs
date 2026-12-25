#if UNITY_ANDROID

using System;
using UnityEngine;

namespace Maptifier.Display
{
    /// <summary>
    /// Android implementation of IDisplayService built on Unity's native multi-display support
    /// (UnityEngine.Display). Unity renders directly to the secondary display on the GPU, so no
    /// per-frame pixel copies are needed. DisplayPresenter owns the camera/canvas that draws the
    /// composite onto the external display; this service only detects and activates the display.
    /// </summary>
    public class AndroidDisplayService : IDisplayService
    {
        private const string SamsungDeXFeature = "com.samsung.android.feature.samsung_dex";

        /// <summary>Unity display index used for projector output. Index 0 is always the phone screen.</summary>
        private const int ExternalDisplayIndex = 1;

        /// <summary>How often (seconds) to check for plug/unplug. Cheap, but no need to do it every frame.</summary>
        private const float PollIntervalSeconds = 0.5f;

        private bool _disposed;
        private bool _initialized;
        private bool _isExternalDisplayConnected;
        private int _externalDisplayId = -1;
        private Vector2Int _externalResolution;
        private float _nextPollTime;

        public bool IsExternalDisplayConnected => _isExternalDisplayConnected;
        public int ExternalDisplayId => _externalDisplayId;
        public Vector2Int ExternalResolution => _externalResolution;

        /// <summary>
        /// Unity's Display API does not expose refresh rate for secondary displays.
        /// 0 means "unknown". Nothing in the app currently depends on this value.
        /// </summary>
        public float ExternalRefreshRate => 0f;

        public event Action<int, Vector2Int, float> OnDisplayConnected;
        public event Action<int> OnDisplayDisconnected;
        public event Action<Vector2Int> OnResolutionChanged;

        public void Initialize()
        {
            if (_initialized || _disposed) return;

            CheckSamsungDeX();
            _nextPollTime = 0f;
            _initialized = true;
            Debug.Log("[AndroidDisplayService] Initialized (Unity multi-display)");

            // Check immediately so a projector plugged in before launch is picked up right away.
            PollNow();
        }

        public void PollDisplayState()
        {
            if (!_initialized || _disposed) return;
            if (Time.unscaledTime < _nextPollTime) return;

            PollNow();
        }

        private void PollNow()
        {
            _nextPollTime = Time.unscaledTime + PollIntervalSeconds;

            try
            {
                var displays = UnityEngine.Display.displays;
                var hasExternal = displays != null && displays.Length > ExternalDisplayIndex;

                if (hasExternal)
                {
                    var external = displays[ExternalDisplayIndex];

                    // Unity only draws to a secondary display after it has been activated.
                    // A display cannot be deactivated once active; it simply stops existing when unplugged.
                    if (!external.active)
                    {
                        external.Activate();
                        Debug.Log("[AndroidDisplayService] Activated external display.");
                    }

                    var resolution = new Vector2Int(external.systemWidth, external.systemHeight);

                    if (!_isExternalDisplayConnected)
                    {
                        _isExternalDisplayConnected = true;
                        _externalDisplayId = ExternalDisplayIndex;
                        _externalResolution = resolution;
                        Debug.Log($"[AndroidDisplayService] Display connected: index={ExternalDisplayIndex}, resolution={resolution.x}x{resolution.y}");
                        OnDisplayConnected?.Invoke(_externalDisplayId, resolution, ExternalRefreshRate);
                    }
                    else if (resolution != _externalResolution)
                    {
                        _externalResolution = resolution;
                        Debug.Log($"[AndroidDisplayService] Display resolution changed: {resolution.x}x{resolution.y}");
                        OnResolutionChanged?.Invoke(resolution);
                    }
                }
                else if (_isExternalDisplayConnected)
                {
                    var disconnectedId = _externalDisplayId;
                    _isExternalDisplayConnected = false;
                    _externalDisplayId = -1;
                    _externalResolution = default;
                    Debug.Log($"[AndroidDisplayService] Display disconnected: index={disconnectedId}");
                    OnDisplayDisconnected?.Invoke(disconnectedId);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[AndroidDisplayService] PollDisplayState error: {ex.Message}");
            }
        }

        /// <summary>
        /// No-op. Output is drawn on the GPU by DisplayPresenter's output camera/canvas, which
        /// targets the external display directly. Kept to satisfy IDisplayService.
        /// </summary>
        public void PresentFrame(RenderTexture compositeRT)
        {
        }

        public void Shutdown()
        {
            if (!_initialized) return;

            _initialized = false;
            _isExternalDisplayConnected = false;
            _externalDisplayId = -1;
            _externalResolution = default;
            Debug.Log("[AndroidDisplayService] Shutdown");
        }

        public void Dispose()
        {
            if (_disposed) return;

            Shutdown();
            _disposed = true;
            GC.SuppressFinalize(this);
        }

        private static void CheckSamsungDeX()
        {
#if !UNITY_EDITOR
            try
            {
                using var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
                if (activity == null) return;

                using var pm = activity.Call<AndroidJavaObject>("getPackageManager");
                if (pm == null) return;

                if (pm.Call<bool>("hasSystemFeature", SamsungDeXFeature))
                {
                    Debug.LogWarning("[AndroidDisplayService] Samsung DeX detected. If the projector shows the DeX desktop, turn DeX off and reconnect.");
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[AndroidDisplayService] DeX check failed: {ex.Message}");
            }
#endif
        }
    }
}

#endif
