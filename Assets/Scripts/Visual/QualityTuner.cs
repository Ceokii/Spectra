using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Spectra
{
    /// <summary>
    /// Three presets tuned for laptops / PC-VR (target: GTX 1660 + Quest 2 over Link), applied at runtime on the
    /// active URP asset. v2: in VR the render scale also adapts to the measured frame rate, so the denser worlds
    /// never drop below the headset refresh for long (VR comfort matters more than a few pixels).
    /// </summary>
    public static class QualityTuner
    {
        static float _maxScale = 1f, _minScale = 0.75f, _scale = 1f;
        static float _avgDt = 1f / 72f, _lowTimer, _highTimer;

        public static void Apply(QualityLevel q)
        {
            var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (urp == null) return;
            bool xr = XRRig.XRActive;
            switch (q)
            {
                case QualityLevel.Low:
                    _maxScale = xr ? 0.8f : 0.85f;
                    urp.msaaSampleCount = 2;
                    urp.shadowDistance = 0f;
                    break;
                case QualityLevel.Medium:
                    _maxScale = xr ? 0.9f : 1f;
                    urp.msaaSampleCount = 2;
                    urp.shadowDistance = 60f;
                    break;
                default:
                    _maxScale = 1f;
                    urp.msaaSampleCount = xr ? 2 : 4;   // VR: 2x MSAA + full resolution looks cleaner than 4x at lower scale
                    urp.shadowDistance = xr ? 85f : 110f;
                    break;
            }
            _minScale = Mathf.Min(_maxScale, 0.72f);
            _scale = _maxScale;
            urp.renderScale = _scale;
        }

        /// <summary>Called every frame (VR only): lowers the render scale when frames are missed, raises it back slowly.</summary>
        public static void Tick(float unscaledDt)
        {
            if (!XRRig.XRActive || unscaledDt <= 0f || unscaledDt > 0.25f) return;
            var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (urp == null) return;
            const float hz = 72f;   // Quest 2 over Link default; at 80/90 Hz the same margins still hold
            _avgDt = Mathf.Lerp(_avgDt, unscaledDt, 0.05f);
            float fps = 1f / _avgDt;
            if (fps < hz * 0.9f) { _lowTimer += unscaledDt; _highTimer = 0f; }
            else if (fps > hz * 0.97f) { _highTimer += unscaledDt; _lowTimer = 0f; }
            else { _lowTimer = 0f; _highTimer = 0f; }

            if (_lowTimer > 2f && _scale > _minScale)
            {
                _scale = Mathf.Max(_minScale, _scale - 0.05f);
                urp.renderScale = _scale;
                _lowTimer = 0f;
                Debug.Log($"[SPECTRA] VR render scale -> {_scale:0.00} (fps {fps:0} / {hz:0})");
            }
            else if (_highTimer > 12f && _scale < _maxScale)
            {
                _scale = Mathf.Min(_maxScale, _scale + 0.05f);
                urp.renderScale = _scale;
                _highTimer = 0f;
            }
        }
    }
}
