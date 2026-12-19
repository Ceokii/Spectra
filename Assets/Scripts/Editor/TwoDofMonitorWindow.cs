using System;
using System.IO.MemoryMappedFiles;
using UnityEditor;
using UnityEngine;

namespace Spectra.EditorTools
{
    /// <summary>
    /// Window > SPECTRA > 2-DOF Monitor: reads the shared memory "2DOFMemoryDataGrabber" exactly like the
    /// x-dof emulator does and draws the platform pose. Works in Play mode and with a running build.
    /// </summary>
    public class TwoDofMonitorWindow : EditorWindow
    {
        readonly double[] _data = new double[6];
        string _status = "";
        MemoryMappedFile _mmf;

        [MenuItem("Tools/SPECTRA/2-DOF Monitor")]
        static void Open() => GetWindow<TwoDofMonitorWindow>("2-DOF Monitor");

        void OnEnable() => EditorApplication.update += Repaint;
        void OnDisable()
        {
            EditorApplication.update -= Repaint;
            _mmf?.Dispose();
            _mmf = null;
        }

        void Read()
        {
            try
            {
                if (_mmf == null) _mmf = MemoryMappedFile.OpenExisting("2DOFMemoryDataGrabber");
                using (var acc = _mmf.CreateViewAccessor(0, 48, MemoryMappedFileAccess.Read))
                    acc.ReadArray(0, _data, 0, 6);
                _status = "Общая память найдена";
            }
            catch (Exception)
            {
                _mmf = null;
                Array.Clear(_data, 0, 6);
                _status = "2DOFMemoryDataGrabber не найден — запустите игру (вывод «2-DOF»)";
            }
        }

        void OnGUI()
        {
            Read();
            EditorGUILayout.LabelField("2DOFMemoryDataGrabber", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(_status);
            EditorGUILayout.Space();
            EditorGUILayout.LabelField($"Angles   X (тангаж) {_data[0]:0.00}°   Y {_data[1]:0.00}°   Z (крен) {_data[2]:0.00}°");
            EditorGUILayout.LabelField($"Velocity X {_data[3]:0.00}   Y {_data[4]:0.00}   Z {_data[5]:0.00} м/с");
            var r = GUILayoutUtility.GetRect(position.width - 20, 180);
            DrawSeat(new Rect(r.x, r.y, r.width * 0.5f, r.height), (float)_data[0], "тангаж (вид сбоку)");
            DrawSeat(new Rect(r.x + r.width * 0.5f, r.y, r.width * 0.5f, r.height), -(float)_data[2], "крен (вид сзади)");
        }

        static void DrawSeat(Rect r, float angle, string label)
        {
            var c = r.center + new Vector2(0, 20);
            Handles.color = new Color(1, 1, 1, 0.2f);
            Handles.DrawLine(new Vector3(r.x + 10, c.y + 30), new Vector3(r.xMax - 10, c.y + 30));
            var rot = Quaternion.Euler(0, 0, angle);
            Vector3 P(float x, float y) => (Vector3)c + rot * new Vector3(x, y, 0);
            Handles.color = new Color(0.45f, 0.85f, 1f);
            Handles.DrawAAPolyLine(6f, P(-70, 0), P(70, 0));
            Handles.DrawAAPolyLine(6f, P(-55, 0), P(-55, -55));
            GUI.Label(new Rect(r.x, r.yMax - 20, r.width, 20), $"{label}: {angle:0.0}°", EditorStyles.centeredGreyMiniLabel);
        }
    }
}
