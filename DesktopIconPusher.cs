using System;
using System.Runtime.InteropServices;
using System.Windows;

namespace Widget_base1
{
    /// <summary>
    /// Win32 P/Invoke를 이용해 바탕화면 아이콘을 이동시키는 유틸리티.
    ///
    /// 동작 원리:
    ///   Explorer.exe가 관리하는 바탕화면 SysListView32 컨트롤에
    ///   크로스 프로세스 메모리(VirtualAllocEx / ReadProcessMemory / WriteProcessMemory)를
    ///   통해 LVM_GETITEMPOSITION / LVM_SETITEMPOSITION32 메시지를 보낸다.
    ///
    /// 제약사항:
    ///   - 바탕화면 우클릭 → "아이콘 자동 정렬"이 꺼져 있어야 이동이 유지된다.
    ///     켜져 있으면 아이콘이 즉시 원위치로 되돌아간다.
    ///   - Explorer가 셸로 실행 중이어야 한다.
    ///   - 일부 AV/EDR 소프트웨어가 크로스 프로세스 메모리 쓰기를 경고할 수 있다.
    ///   - 가상 데스크톱(Virtual Desktop)이 여러 개일 경우 현재 활성 데스크톱에만 적용된다.
    /// </summary>
    public static class DesktopIconPusher
    {
        // ── Win32 P/Invoke ──────────────────────────────────────────

        [DllImport("user32.dll")]
        private static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("user32.dll")]
        private static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter,
            string lpszClass, string lpszWindow);

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        // 창 스타일 읽기/쓰기 — 크로스 프로세스 가능 (커널 구조체 조작)
        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        // 바탕화면 아이콘 격자 간격 조회
        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int nIndex);

        [DllImport("kernel32.dll")]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll")]
        private static extern IntPtr VirtualAllocEx(IntPtr hProcess, IntPtr lpAddress,
            uint dwSize, uint flAllocationType, uint flProtect);

        [DllImport("kernel32.dll")]
        private static extern bool VirtualFreeEx(IntPtr hProcess, IntPtr lpAddress,
            uint dwSize, uint dwFreeType);

        [DllImport("kernel32.dll")]
        private static extern bool WriteProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress,
            byte[] lpBuffer, uint nSize, out IntPtr lpNumberOfBytesWritten);

        [DllImport("kernel32.dll")]
        private static extern bool ReadProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress,
            byte[] lpBuffer, uint nSize, out IntPtr lpNumberOfBytesRead);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr hObject);

        // ── ListView 메시지 상수 ────────────────────────────────────

        private const int LVM_FIRST             = 0x1000;
        private const int LVM_GETITEMCOUNT      = LVM_FIRST + 4;
        private const int LVM_GETITEMPOSITION   = LVM_FIRST + 16;
        private const int LVM_SETITEMPOSITION32 = LVM_FIRST + 49;

        // ── 창 스타일 상수 ──────────────────────────────────────────

        private const int GWL_STYLE       = -16;
        private const int LVS_AUTOARRANGE = 0x0100;  // 아이콘 자동 정렬 플래그

        // ── 바탕화면 아이콘 격자 ────────────────────────────────────
        // SM_CXICONSPACING / SM_CYICONSPACING : 대형 아이콘 격자 셀 크기 (물리 픽셀)
        // 기본값은 보통 75~100 px (DPI·설정에 따라 다름)
        private const int SM_CXICONSPACING = 38;
        private const int SM_CYICONSPACING = 39;

        private static int GridW() => Math.Max(64, GetSystemMetrics(SM_CXICONSPACING));
        private static int GridH() => Math.Max(64, GetSystemMetrics(SM_CYICONSPACING));

        // ── 격자 스냅 헬퍼 ─────────────────────────────────────────
        // Ceil  : v 이상인 가장 가까운 격자 (오른쪽/아래로 밀 때, 위젯 밖으로 나가야 함)
        // Floor : v 이하인 가장 가까운 격자 (왼쪽/위로 밀 때)
        // Round : 가장 가까운 격자 (비밀기 축에서 현재 위치 유지용)
        private static int GSnapCeil   (double v, int g) => (int)(Math.Ceiling(v / g) * g);
        private static int GSnapFloor  (double v, int g) => (int)(Math.Floor  (v / g) * g);
        private static int GSnapNearest(double v, int g) => (int)(Math.Round  (v / g) * g);

        // ── Process 접근 권한 ───────────────────────────────────────

        private const uint PROCESS_VM_OPERATION = 0x0008;
        private const uint PROCESS_VM_READ      = 0x0010;
        private const uint PROCESS_VM_WRITE     = 0x0020;

        // ── VirtualAllocEx 플래그 ───────────────────────────────────

        private const uint MEM_COMMIT     = 0x1000;
        private const uint MEM_RELEASE    = 0x8000;
        private const uint PAGE_READWRITE = 0x04;

        // ── 아이콘 크기 추정치 (DIP) ────────────────────────────────
        private const double ICON_SIZE = 72.0;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X; public int Y; }

        // ══════════════════════════════════════════════════════════════
        // 공개 API
        // ══════════════════════════════════════════════════════════════

        /// <summary>
        /// 지정한 위젯 Rect와 겹치는 바탕화면 아이콘을 Rect 바깥으로 밀어낸다.
        /// 조용히 실패하도록 설계되어 있어 호출자가 예외를 처리할 필요 없다.
        ///
        /// "아이콘 자동 정렬"이 켜져 있으면 위치 설정이 즉시 무효화되므로
        /// 이 메서드는 자동으로 LVS_AUTOARRANGE 플래그를 끈 뒤 아이콘을 이동한다.
        /// Explorer 재시작 전까지만 유효하며, 사용자 레지스트리 설정은 건드리지 않는다.
        /// </summary>
        /// <param name="widgetRect">위젯의 화면 좌표 사각형 (논리 픽셀)</param>
        /// <param name="margin">위젯 테두리에서 아이콘 사이의 추가 여백 (픽셀)</param>
        public static void PushIconsForWidget(Rect widgetRect, double margin = 18)
        {
            if (!EffectSettings.Instance.DesktopIconPush) return;
            try
            {
                // LVS_AUTOARRANGE가 켜져 있으면 위치 변경이 즉시 무효화됨.
                // SetWindowLong으로 해당 비트만 제거 — 크로스 프로세스, 레지스트리 무변경.
                EnsureManualArrangement();
                PushIconsInternal(widgetRect, margin);
            }
            catch { /* 조용히 실패 */ }
        }

        /// <summary>
        /// 현재 "아이콘 자동 정렬" 상태를 반환한다.
        /// true = 자동 정렬 ON (아이콘 위치 변경이 즉시 무효화됨)
        /// </summary>
        public static bool IsAutoArrangeEnabled()
        {
            try
            {
                IntPtr lv = GetDesktopListView();
                if (lv == IntPtr.Zero) return false;
                return (GetWindowLong(lv, GWL_STYLE) & LVS_AUTOARRANGE) != 0;
            }
            catch { return false; }
        }

        /// <summary>
        /// LVS_AUTOARRANGE 플래그를 제거해 수동 아이콘 배치를 가능하게 한다.
        /// GetWindowLong/SetWindowLong은 창 핸들만으로 크로스 프로세스 작동.
        /// </summary>
        public static void EnsureManualArrangement()
        {
            try
            {
                IntPtr lv = GetDesktopListView();
                if (lv == IntPtr.Zero) return;
                int style = GetWindowLong(lv, GWL_STYLE);
                if ((style & LVS_AUTOARRANGE) != 0)
                    SetWindowLong(lv, GWL_STYLE, style & ~LVS_AUTOARRANGE);
            }
            catch { }
        }

        // ══════════════════════════════════════════════════════════════
        // 내부 구현
        // ══════════════════════════════════════════════════════════════

        private static void PushIconsInternal(Rect widgetRect, double margin)
        {
            IntPtr listView = GetDesktopListView();
            if (listView == IntPtr.Zero) return;

            GetWindowThreadProcessId(listView, out uint pid);
            if (pid == 0) return;

            IntPtr hProcess = OpenProcess(
                PROCESS_VM_OPERATION | PROCESS_VM_READ | PROCESS_VM_WRITE,
                false, pid);
            if (hProcess == IntPtr.Zero) return;

            try
            {
                int pointSize = Marshal.SizeOf<POINT>();

                // 원격 프로세스에 POINT 버퍼 할당 (읽기 + 쓰기 공용)
                IntPtr remotePoint = VirtualAllocEx(hProcess, IntPtr.Zero,
                    (uint)pointSize, MEM_COMMIT, PAGE_READWRITE);
                if (remotePoint == IntPtr.Zero) return;

                try
                {
                    int count = (int)(long)SendMessage(listView,
                        LVM_GETITEMCOUNT, IntPtr.Zero, IntPtr.Zero);

                    var wa = SystemParameters.WorkArea;

                    // 감지 범위: 위젯 테두리 밖 20px 이내까지 확장
                    // → 테두리에 바짝 붙은 아이콘도 확실히 밀린다
                    const double detectExpand = 20;
                    var detectRect = new Rect(
                        widgetRect.Left   - detectExpand,
                        widgetRect.Top    - detectExpand,
                        widgetRect.Width  + detectExpand * 2,
                        widgetRect.Height + detectExpand * 2);

                    for (int i = 0; i < count; i++)
                    {
                        var pos = ReadItemPosition(hProcess, listView, remotePoint, i);
                        if (pos == null) continue;

                        var iconRect = new Rect(pos.Value.X, pos.Value.Y,
                            ICON_SIZE, ICON_SIZE);

                        // 감지는 확장된 rect로, 방향 계산은 실제 위젯 rect로
                        if (!iconRect.IntersectsWith(detectRect)) continue;

                        // ── 최소 겹침(min-overlap) 방향 결정 ────────────────────
                        // 각 방향으로 아이콘을 위젯 밖으로 밀어낼 때 필요한 이동량을 구하고,
                        // 가장 이동량이 작은 방향(= 가장 가까운 위젯 테두리 쪽)으로 밀어낸다.
                        // 위젯 중심 기준이 아니라 실제 테두리 기준이므로
                        // 위젯 크기나 비율에 상관없이 직관적인 방향으로 작동한다.
                        double overlapRight  = widgetRect.Right  - iconRect.Left;   // 오른쪽 탈출 비용
                        double overlapLeft   = iconRect.Right   - widgetRect.Left;  // 왼쪽  탈출 비용
                        double overlapBottom = widgetRect.Bottom - iconRect.Top;    // 아래쪽 탈출 비용
                        double overlapTop    = iconRect.Bottom  - widgetRect.Top;   // 위쪽  탈출 비용

                        double minH = Math.Min(overlapRight, overlapLeft);
                        double minV = Math.Min(overlapBottom, overlapTop);

                        int newX = pos.Value.X;
                        int newY = pos.Value.Y;

                        int gw = GridW();
                        int gh = GridH();

                        if (minH <= minV)
                        {
                            // 좌우 밀기
                            // 밀기 축(X): 위젯 밖으로 나가는 첫 번째 격자 위치로 올림/내림
                            // 유지 축(Y): 현재 위치에서 가장 가까운 격자로 스냅 → 정렬 유지
                            newX = overlapRight <= overlapLeft
                                ? GSnapCeil (widgetRect.Right  + margin,             gw)
                                : GSnapFloor(widgetRect.Left   - ICON_SIZE - margin, gw);
                            newY = GSnapNearest(pos.Value.Y, gh);
                        }
                        else
                        {
                            // 상하 밀기
                            newY = overlapBottom <= overlapTop
                                ? GSnapCeil (widgetRect.Bottom + margin,             gh)
                                : GSnapFloor(widgetRect.Top    - ICON_SIZE - margin, gh);
                            newX = GSnapNearest(pos.Value.X, gw);
                        }

                        // 화면 WorkArea 경계 안으로 클램프
                        newX = Math.Max(0, Math.Min(newX, (int)(wa.Width  - ICON_SIZE)));
                        newY = Math.Max(0, Math.Min(newY, (int)(wa.Height - ICON_SIZE)));

                        WriteItemPosition(hProcess, listView, remotePoint, i, newX, newY);
                    }
                }
                finally
                {
                    VirtualFreeEx(hProcess, remotePoint, 0, MEM_RELEASE);
                }
            }
            finally
            {
                CloseHandle(hProcess);
            }
        }

        // ── LVM_GETITEMPOSITION : 아이콘 좌표 읽기 ──────────────────

        private static POINT? ReadItemPosition(IntPtr hProcess, IntPtr listView,
            IntPtr remotePoint, int index)
        {
            SendMessage(listView, LVM_GETITEMPOSITION,
                (IntPtr)index, remotePoint);

            byte[] buf = new byte[Marshal.SizeOf<POINT>()];
            if (!ReadProcessMemory(hProcess, remotePoint, buf,
                (uint)buf.Length, out _))
                return null;

            var handle = GCHandle.Alloc(buf, GCHandleType.Pinned);
            try { return Marshal.PtrToStructure<POINT>(handle.AddrOfPinnedObject()); }
            finally { handle.Free(); }
        }

        // ── LVM_SETITEMPOSITION32 : 아이콘 좌표 쓰기 ───────────────
        // 일반 LVM_SETITEMPOSITION은 16비트 좌표 → 대형 고해상도 모니터에서 오버플로 가능.
        // LVM_SETITEMPOSITION32은 POINT 구조체로 32비트 좌표를 받아 안전하다.

        private static void WriteItemPosition(IntPtr hProcess, IntPtr listView,
            IntPtr remotePoint, int index, int x, int y)
        {
            var pt  = new POINT { X = x, Y = y };
            int sz  = Marshal.SizeOf<POINT>();
            byte[] buf = new byte[sz];

            var handle = GCHandle.Alloc(buf, GCHandleType.Pinned);
            try { Marshal.StructureToPtr(pt, handle.AddrOfPinnedObject(), false); }
            finally { handle.Free(); }

            WriteProcessMemory(hProcess, remotePoint, buf, (uint)sz, out _);
            SendMessage(listView, LVM_SETITEMPOSITION32,
                (IntPtr)index, remotePoint);
        }

        // ── 바탕화면 ListView 핸들 탐색 ─────────────────────────────
        // Windows 10/11 두 가지 계층 구조를 모두 시도한다.

        private static IntPtr GetDesktopListView()
        {
            // 방법 1: Progman → SHELLDLL_DefView → SysListView32
            IntPtr progman = FindWindow("Progman", null);
            if (progman != IntPtr.Zero)
            {
                IntPtr shellDll = FindWindowEx(progman, IntPtr.Zero,
                    "SHELLDLL_DefView", null);
                if (shellDll != IntPtr.Zero)
                {
                    IntPtr lv = FindWindowEx(shellDll, IntPtr.Zero,
                        "SysListView32", null);
                    if (lv != IntPtr.Zero) return lv;
                }
            }

            // 방법 2: WorkerW → SHELLDLL_DefView → SysListView32
            // (멀티모니터 또는 특정 Windows 빌드)
            IntPtr workerW = IntPtr.Zero;
            while (true)
            {
                workerW = FindWindowEx(IntPtr.Zero, workerW, "WorkerW", null);
                if (workerW == IntPtr.Zero) break;

                IntPtr shellDll = FindWindowEx(workerW, IntPtr.Zero,
                    "SHELLDLL_DefView", null);
                if (shellDll == IntPtr.Zero) continue;

                IntPtr lv = FindWindowEx(shellDll, IntPtr.Zero,
                    "SysListView32", null);
                if (lv != IntPtr.Zero) return lv;
            }
            return IntPtr.Zero;
        }
    }
}
