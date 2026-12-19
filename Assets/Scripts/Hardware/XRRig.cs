using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR.Management;

namespace Spectra
{
    /// <summary>
    /// Seated VR rig (OpenXR, e.g. Meta Quest via Link) with automatic fallback to a desktop camera
    /// when no headset is available. Recenter puts the eyes exactly at the cockpit eye point.
    /// </summary>
    public class XRRig : MonoBehaviour
    {
        public static bool XRActive { get; private set; }
        public static string Status { get; private set; } = "Монитор";

        public Transform cameraOffset;
        public Camera cam;
        public Vector3 desktopEye = new Vector3(0f, 0.14f, -0.3f);
        public float desktopPitch = 8f;
        public float desktopFov = 72f;

        TrackedPoseDriver _tpd;
        float _shake;
        Vector3 _shakeOffset;

        IEnumerator Start()
        {
            var settings = GameSettings.Load();
            if (settings.vrEnabled && !AutoTest.Enabled)
                yield return StartXR();
            ConfigureCamera();
            yield return null;
            Recenter();
        }

        IEnumerator StartXR()
        {
            var general = XRGeneralSettings.Instance;
            var mgr = general != null ? general.Manager : null;
            if (mgr == null)
            {
                Status = "XR не настроен — режим монитора";
                yield break;
            }
            if (mgr.activeLoader == null)
                yield return mgr.InitializeLoader();
            if (mgr.activeLoader == null)
            {
                Status = "Шлем не найден — режим монитора";
                Debug.Log("[SPECTRA] XR loader failed, desktop mode");
                yield break;
            }
            mgr.StartSubsystems();
            XRActive = true;
            Status = "VR: " + mgr.activeLoader.name.Replace("Loader", "");
            Debug.Log("[SPECTRA] XR started with " + mgr.activeLoader.name);
        }

        void ConfigureCamera()
        {
            if (XRActive)
            {
                _tpd = cam.gameObject.GetComponent<TrackedPoseDriver>();
                if (_tpd == null) _tpd = cam.gameObject.AddComponent<TrackedPoseDriver>();
                var pos = new InputAction("HeadPos", binding: "<XRHMD>/centerEyePosition");
                var rot = new InputAction("HeadRot", binding: "<XRHMD>/centerEyeRotation");
                pos.Enable();
                rot.Enable();
                _tpd.positionInput = new InputActionProperty(pos);
                _tpd.rotationInput = new InputActionProperty(rot);
                _tpd.trackingType = TrackedPoseDriver.TrackingType.RotationAndPosition;
                _tpd.updateType = TrackedPoseDriver.UpdateType.UpdateAndBeforeRender;
                cam.nearClipPlane = 0.03f;
            }
            else
            {
                cam.transform.localPosition = desktopEye;
                cam.transform.localRotation = Quaternion.Euler(desktopPitch, 0f, 0f);
                cam.fieldOfView = desktopFov;
                cam.nearClipPlane = 0.05f;
            }
        }

        /// <summary>Seated recenter: cancel head yaw and position so the eyes sit at the cockpit eye point.</summary>
        public void Recenter()
        {
            if (!XRActive || cam == null) return;
            var head = cam.transform.localPosition;
            float yaw = cam.transform.localEulerAngles.y;
            var rot = Quaternion.Euler(0f, -yaw, 0f);
            cameraOffset.localRotation = rot;
            cameraOffset.localPosition = -(rot * head);
            Debug.Log("[SPECTRA] recentered");
        }

        public void Shake(float amount)
        {
            if (XRActive) return;   // never shake the camera in VR (comfort), the platform does that job
            _shake = Mathf.Max(_shake, amount);
        }

        void LateUpdate()
        {
            if (XRActive || cam == null) return;
            _shake = Mathf.MoveTowards(_shake, 0f, Time.unscaledDeltaTime * 1.8f);
            _shakeOffset = Random.insideUnitSphere * 0.05f * _shake * _shake;
            cam.transform.localPosition = desktopEye + _shakeOffset;
        }

        void OnApplicationQuit()
        {
            var mgr = XRGeneralSettings.Instance != null ? XRGeneralSettings.Instance.Manager : null;
            if (mgr != null && mgr.activeLoader != null)
            {
                mgr.StopSubsystems();
                mgr.DeinitializeLoader();
            }
        }
    }
}
