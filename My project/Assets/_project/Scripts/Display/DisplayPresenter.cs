using UnityEngine;
using UnityEngine.UI;
using Maptifier.Core;

namespace Maptifier.Display
{
    /// <summary>
    /// MonoBehaviour that bridges IDisplayService to the game loop. Polls display state,
    /// publishes EventBus events for connect/disconnect, and owns the "output view": a camera and
    /// overlay canvas that target the external display and show the composite full-screen
    /// (letterboxed to keep its aspect ratio). Everything stays on the GPU; no pixel copies.
    /// Added automatically by AppBootstrapper, so it does not need to be placed in a scene.
    /// In the Unity editor, the output appears in the Game view under "Display 2".
    /// </summary>
    public class DisplayPresenter : MonoBehaviour
    {
        private IDisplayService _displayService;
        private bool _subscribed;

        private GameObject _outputRoot;
        private RawImage _outputImage;
        private AspectRatioFitter _aspectFitter;
        private int _outputDisplayIndex = -1;

        private void Awake()
        {
            if (!ServiceLocator.TryGet<IDisplayService>(out _displayService) || _displayService == null)
            {
                Debug.LogWarning("[DisplayPresenter] IDisplayService not found in ServiceLocator.");
                return;
            }

            _displayService.Initialize();
            SubscribeToEvents();
        }

        private void Update()
        {
            _displayService?.PollDisplayState();
        }

        private void LateUpdate()
        {
            if (_displayService == null) return;

            // State-driven (not only event-driven): the editor mock reports "connected" before
            // this component exists, so check the current state every frame. This is cheap.
            if (_displayService.IsExternalDisplayConnected)
            {
                EnsureOutputView(_displayService.ExternalDisplayId);
                UpdateOutputTexture();
            }
            else if (_outputRoot != null)
            {
                DestroyOutputView();
            }

            var compositeRT = GetCompositeRT();
            if (compositeRT != null)
                _displayService.PresentFrame(compositeRT);
        }

        private void OnDestroy()
        {
            DestroyOutputView();
            UnsubscribeFromEvents();
            _displayService?.Shutdown();
            _displayService = null;
        }

        private static RenderTexture GetCompositeRT()
        {
            return ServiceLocator.TryGet<CompositeRenderer>(out var composite) && composite != null
                ? composite.CompositeRT
                : null;
        }

        private void EnsureOutputView(int displayIndex)
        {
            if (_outputRoot != null && _outputDisplayIndex == displayIndex) return;
            if (_outputRoot != null) DestroyOutputView();

            // Never draw the output view on display 0 (the phone screen) - it would cover the app UI.
            if (displayIndex < 1)
            {
                Debug.LogWarning($"[DisplayPresenter] Ignoring invalid external display index {displayIndex}.");
                return;
            }

            _outputDisplayIndex = displayIndex;
            _outputRoot = new GameObject("[ExternalOutput]");
            _outputRoot.transform.SetParent(transform, false);

            // Camera that clears the external display to black. It renders nothing else (culling mask 0);
            // the composite is drawn by the overlay canvas below.
            var cameraGo = new GameObject("ExternalOutputCamera");
            cameraGo.transform.SetParent(_outputRoot.transform, false);
            var outputCamera = cameraGo.AddComponent<Camera>();
            outputCamera.targetDisplay = displayIndex;
            outputCamera.clearFlags = CameraClearFlags.SolidColor;
            outputCamera.backgroundColor = Color.black;
            outputCamera.cullingMask = 0;
            outputCamera.orthographic = true;
            outputCamera.useOcclusionCulling = false;
            outputCamera.allowHDR = false;
            outputCamera.allowMSAA = false;

            // Overlay canvas on the external display.
            var canvasGo = new GameObject("ExternalOutputCanvas", typeof(RectTransform));
            canvasGo.transform.SetParent(_outputRoot.transform, false);
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.targetDisplay = displayIndex;
            canvas.pixelPerfect = false;

            // Full-screen image showing the composite, letterboxed to keep its aspect ratio.
            var imageGo = new GameObject("CompositeImage", typeof(RectTransform));
            imageGo.transform.SetParent(canvasGo.transform, false);
            var rect = (RectTransform)imageGo.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            _outputImage = imageGo.AddComponent<RawImage>();
            _outputImage.color = Color.white;
            _outputImage.raycastTarget = false;

            _aspectFitter = imageGo.AddComponent<AspectRatioFitter>();
            _aspectFitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            _aspectFitter.aspectRatio = 16f / 9f;

            Debug.Log($"[DisplayPresenter] Output view created on display {displayIndex}.");
        }

        private void UpdateOutputTexture()
        {
            if (_outputImage == null) return;

            // The composite texture is created at runtime and may be recreated, so re-check each frame.
            var compositeRT = GetCompositeRT();
            if (_outputImage.texture != compositeRT)
                _outputImage.texture = compositeRT;

            _outputImage.enabled = compositeRT != null;

            if (compositeRT != null && compositeRT.height > 0 && _aspectFitter != null)
            {
                var ratio = (float)compositeRT.width / compositeRT.height;
                if (Mathf.Abs(_aspectFitter.aspectRatio - ratio) > 0.001f)
                    _aspectFitter.aspectRatio = ratio;
            }
        }

        private void DestroyOutputView()
        {
            if (_outputRoot != null)
            {
                Destroy(_outputRoot);
                Debug.Log($"[DisplayPresenter] Output view removed from display {_outputDisplayIndex}.");
            }

            _outputRoot = null;
            _outputImage = null;
            _aspectFitter = null;
            _outputDisplayIndex = -1;
        }

        private void SubscribeToEvents()
        {
            if (_displayService == null || _subscribed) return;

            _displayService.OnDisplayConnected += HandleDisplayConnected;
            _displayService.OnDisplayDisconnected += HandleDisplayDisconnected;
            _subscribed = true;
        }

        private void UnsubscribeFromEvents()
        {
            if (_displayService == null || !_subscribed) return;

            _displayService.OnDisplayConnected -= HandleDisplayConnected;
            _displayService.OnDisplayDisconnected -= HandleDisplayDisconnected;
            _subscribed = false;
        }

        private void HandleDisplayConnected(int displayId, Vector2Int resolution, float refreshRate)
        {
            EventBus.Publish(new DisplayConnectedEvent(displayId, resolution, refreshRate));
        }

        private void HandleDisplayDisconnected(int displayId)
        {
            EventBus.Publish(new DisplayDisconnectedEvent(displayId));
        }
    }
}
