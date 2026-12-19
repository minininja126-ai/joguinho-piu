using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Kinesis.Core;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Kinesis.Input
{
    public class RawMouseInput : MonoBehaviour
    {
        // Overwatch exact yaw constant: 0.0066 degrees per mouse count per 1.0 sensitivity
        public const float OverwatchYawConst = 0.0066f;

        private struct RingPacket
        {
            public double relTimeSec;
            public int dx;
            public int dy;
        }

        public bool IsRawInputActive { get; private set; }
        public string StatusText { get; private set; } = "Input Padrão";

        private int _accumX;
        private int _accumY;
        private readonly RingPacket[] _ring = new RingPacket[2048];
        private int _ringWrite;
        private int _ringRead;
        private readonly double[] _pollTimes = new double[1024];
        private int _pollWrite;
        private int _pollRead;
        private double _blockStartSec;
        private double _pauseStartSec;
        private bool _paused;
        private static readonly double TickToSec = 1.0 / Stopwatch.Frequency;

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        private const int GWLP_WNDPROC = -4;
        private const uint WM_INPUT = 0x00FF;
        private const uint RID_INPUT = 0x10000003;
        private const uint RIM_TYPEMOUSE = 0;
        private const ushort MOUSE_MOVE_ABSOLUTE = 0x01;

        [StructLayout(LayoutKind.Sequential)]
        private struct RAWINPUTDEVICE
        {
            public ushort usUsagePage;
            public ushort usUsage;
            public uint dwFlags;
            public IntPtr hwndTarget;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RAWINPUTHEADER
        {
            public uint dwType;
            public uint dwSize;
            public IntPtr hDevice;
            public IntPtr wParam;
        }

        private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] pRawInputDevices, uint uiNumDevices, uint cbSize);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetRawInputData(IntPtr hRawInput, uint uiCommand, byte[] pData, ref uint pcbSize, uint cbSizeHeader);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
        private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll", EntryPoint = "CallWindowProcW")]
        private static extern IntPtr CallWindowProc(IntPtr lpPrevWndFunc, IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern IntPtr GetActiveWindow();

        [DllImport("user32.dll")]
        private static extern bool EnumThreadWindows(uint dwThreadId, EnumWindowsProc lpfn, IntPtr lParam);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        private IntPtr _hwnd = IntPtr.Zero;
        private IntPtr _prevWndProc = IntPtr.Zero;
        private WndProcDelegate _newWndProc;
        private GCHandle _wndProcHandle;
        private byte[] _rawBuffer = new byte[128];
        private uint _headerSize;
        private bool _hooked;
#endif

        private void Awake()
        {
            InitializeRawInput();
        }

        private void InitializeRawInput()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            try
            {
                _headerSize = (uint)Marshal.SizeOf(typeof(RAWINPUTHEADER));
                _hwnd = GetActiveWindow();
                if (_hwnd == IntPtr.Zero)
                {
                    uint tid = GetCurrentThreadId();
                    EnumThreadWindows(tid, (h, lp) =>
                    {
                        _hwnd = h;
                        return false;
                    }, IntPtr.Zero);
                }

                if (_hwnd == IntPtr.Zero)
                {
                    StatusText = "Fallback (HWND não encontrado)";
                    Debug.LogWarning("[Kinesis] RawMouseInput: HWND não encontrado, usando fallback Unity.");
                    return;
                }

                var rid = new RAWINPUTDEVICE[1];
                rid[0].usUsagePage = 0x01; // Generic Desktop
                rid[0].usUsage = 0x02;     // Mouse
                rid[0].dwFlags = 0;
                rid[0].hwndTarget = _hwnd;

                if (!RegisterRawInputDevices(rid, 1, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE))))
                {
                    StatusText = "Fallback (RegisterRawInputDevices falhou)";
                    Debug.LogWarning("[Kinesis] RegisterRawInputDevices falhou: " + Marshal.GetLastWin32Error());
                    return;
                }

                _newWndProc = CustomWndProc;
                _wndProcHandle = GCHandle.Alloc(_newWndProc);
                IntPtr newPtr = Marshal.GetFunctionPointerForDelegate(_newWndProc);
                _prevWndProc = SetWindowLongPtr(_hwnd, GWLP_WNDPROC, newPtr);
                if (_prevWndProc == IntPtr.Zero)
                {
                    if (_wndProcHandle.IsAllocated) _wndProcHandle.Free();
                    StatusText = "Fallback (SetWindowLongPtr falhou)";
                    Debug.LogWarning("[Kinesis] SetWindowLongPtr falhou: " + Marshal.GetLastWin32Error());
                    return;
                }

                _hooked = true;
                IsRawInputActive = true;
                StatusText = "Win32 Raw Input Ativo (1:1 Sensor)";
                Debug.Log("[Kinesis] RawMouseInput Win32 WM_INPUT inicializado com sucesso.");
            }
            catch (Exception ex)
            {
                IsRawInputActive = false;
                StatusText = "Fallback (" + ex.Message + ")";
                Debug.LogWarning("[Kinesis] Erro ao inicializar RawMouseInput: " + ex.Message);
            }
#else
            IsRawInputActive = false;
            StatusText = "Editor Input (GetAxisRaw)";
#endif
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        private IntPtr CustomWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            if (msg == WM_INPUT)
            {
                uint size = 0;
                GetRawInputData(lParam, RID_INPUT, null, ref size, _headerSize);
                if (size > 0 && size <= 1024)
                {
                    if (_rawBuffer.Length < size)
                        _rawBuffer = new byte[size];

                    if (GetRawInputData(lParam, RID_INPUT, _rawBuffer, ref size, _headerSize) == size)
                    {
                        uint dwType = BitConverter.ToUInt32(_rawBuffer, 0);
                        if (dwType == RIM_TYPEMOUSE && size >= _headerSize + 20)
                        {
                            ushort usFlags = BitConverter.ToUInt16(_rawBuffer, (int)_headerSize);
                            if ((usFlags & MOUSE_MOVE_ABSOLUTE) == 0 && !_paused)
                            {
                                int dx = BitConverter.ToInt32(_rawBuffer, (int)_headerSize + 12);
                                int dy = BitConverter.ToInt32(_rawBuffer, (int)_headerSize + 16);
                                double nowSec = Stopwatch.GetTimestamp() * TickToSec;
                                if (dx != 0 || dy != 0)
                                {
                                    int nextP = (_pollWrite + 1) & 1023;
                                    if (nextP != _pollRead)
                                    {
                                        _pollTimes[_pollWrite] = nowSec;
                                        _pollWrite = nextP;
                                    }
                                }
                                _accumX += dx;
                                _accumY += dy;
                                int nextW = (_ringWrite + 1) & 2047;
                                if (nextW != _ringRead)
                                {
                                    _ring[_ringWrite] = new RingPacket
                                    {
                                        relTimeSec = nowSec - _blockStartSec,
                                        dx = dx,
                                        dy = dy
                                    };
                                    _ringWrite = nextW;
                                }
                            }
                        }
                    }
                }
            }

            return CallWindowProc(_prevWndProc, hWnd, msg, wParam, lParam);
        }
#endif

        public void SetPaused(bool paused)
        {
            if (paused == _paused) return;
            double now = Stopwatch.GetTimestamp() * TickToSec;
            if (paused)
            {
                _paused = true;
                _pauseStartSec = now;
            }
            else
            {
                _blockStartSec += (now - _pauseStartSec);
                _paused = false;
            }
            _accumX = 0;
            _accumY = 0;
            _ringRead = 0;
            _ringWrite = 0;
        }

        public void ResetAccumulator()
        {
            _paused = false;
            _accumX = 0;
            _accumY = 0;
            _ringRead = 0;
            _ringWrite = 0;
            _blockStartSec = Stopwatch.GetTimestamp() * TickToSec;
        }

        public void DrainRawSamples(List<RawMouseSample> dest, float owSensitivity, float sensMultiplier, float frameEnd, float dt)
        {
            dest.Clear();
            float scale = Mathf.Max(0.05f, owSensitivity) * Mathf.Max(0.05f, sensMultiplier) * OverwatchYawConst;

            if (IsRawInputActive)
            {
                // Stopwatch is monotonic. Align packet ages to the same clock as the samples
                // even after a long frame, a paused game or a delayed first update.
                double now = Stopwatch.GetTimestamp() * TickToSec - _blockStartSec;
                while (_ringRead != _ringWrite)
                {
                    RingPacket p = _ring[_ringRead];
                    _ringRead = (_ringRead + 1) & 2047;
                    dest.Add(new RawMouseSample
                    {
                        timestampSec = frameEnd - Math.Min(dt,Math.Max(0,now - p.relTimeSec)),
                        deltaYawDeg = p.dx * scale,
                        deltaPitchDeg = -p.dy * scale
                    });
                }
                return;
            }

            float mx = UnityEngine.Input.GetAxisRaw("Mouse X");
            float my = UnityEngine.Input.GetAxisRaw("Mouse Y");
            if (Mathf.Abs(mx) > 1e-4f || Mathf.Abs(my) > 1e-4f)
            {
                dest.Add(new RawMouseSample
                {
                    timestampSec = frameEnd,
                    deltaYawDeg = mx * 10f * scale,
                    deltaPitchDeg = my * 10f * scale
                });
            }
        }

        public void DrainPollingTimestamps(HardwareTelemetryTracker tracker)
        {
            if (tracker == null) return;
            while (_pollRead != _pollWrite)
            {
                double t = _pollTimes[_pollRead];
                _pollRead = (_pollRead + 1) & 1023;
                tracker.RecordMousePacketTime(t);
            }
        }

        public bool ConsumeRawCounts(out int dx, out int dy)
        {
            if (IsRawInputActive)
            {
                dx = _accumX;
                dy = _accumY;
                _accumX = 0;
                _accumY = 0;
                return true;
            }
            dx = Mathf.RoundToInt(UnityEngine.Input.GetAxisRaw("Mouse X") * 10f);
            dy = Mathf.RoundToInt(-UnityEngine.Input.GetAxisRaw("Mouse Y") * 10f);
            return false;
        }

        public void ConsumeDeltaDegrees(float owSensitivity, float sensMultiplier, out float deltaYawDeg, out float deltaPitchDeg)
        {
            float scale = Mathf.Max(0.05f, owSensitivity) * Mathf.Max(0.05f, sensMultiplier) * OverwatchYawConst;

            if (IsRawInputActive)
            {
                int dx = _accumX;
                int dy = _accumY;
                _accumX = 0;
                _accumY = 0;
                deltaYawDeg = dx * scale;
                deltaPitchDeg = -dy * scale; // Mouse up (negative dy) pitches up (+pitch)
                return;
            }

            // Clean fallback for Unity Editor / non-raw-hook contexts
            float mx = UnityEngine.Input.GetAxisRaw("Mouse X");
            float my = UnityEngine.Input.GetAxisRaw("Mouse Y");
            // Unity's GetAxisRaw mouse scale is ~0.1x pixel counts; approximate counts (~10 per unit)
            deltaYawDeg = mx * 10f * scale;
            deltaPitchDeg = my * 10f * scale;
        }

        private void CleanupHook()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (_hooked && _hwnd != IntPtr.Zero && _prevWndProc != IntPtr.Zero)
            {
                SetWindowLongPtr(_hwnd, GWLP_WNDPROC, _prevWndProc);
                _hooked = false;
                _prevWndProc = IntPtr.Zero;
            }
            if (_wndProcHandle.IsAllocated)
                _wndProcHandle.Free();
#endif
        }

        private void OnDestroy() => CleanupHook();
        private void OnApplicationQuit() => CleanupHook();
    }
}
