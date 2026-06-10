// =====================================================================
// WidgetGridManager.cs — 고정 규격 그리드 + 테두리 자석 시스템
// =====================================================================
// [v2 개선사항]
//   1. CanPlace 버그 수정
//      - 구버전: moved 집합(skip)에 속한 위젯을 충돌 검사에서 제외
//        → 두 위젯이 같은 셀로 이동하는 겹침 현상
//      - 수정: virt를 정직하게 확인 (self만 제외). 이미 이동한 위젯의
//        새 위치가 virt에 반영돼 있으므로 정확한 충돌 감지 가능.
//
//   2. FindEmpty 개선
//      - 구버전: 4방향 BFS → 우선 방향이 없어 엉뚱한 방향으로 밀려남
//      - 수정: 밀어내기 방향으로 선형 탐색 → 직관적 도미노 효과
//
//   3. 테두리 자석 효과
//      - TryEdgeSnapLive : 드래그 중 실시간 테두리 흡착 (Gutter 간격 유지)
//      - OnDrop 시 테두리 스냅 먼저, 없으면 그리드 스냅으로 폴백
// =====================================================================

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace Widget_base1
{
    public sealed class WidgetGridManager
    {
        // ── 격자 상수 ───────────────────────────────────────────────
        public const double CellWidth  = 80.0;
        public const double CellHeight = 80.0;
        public const double Gutter     = 12.0;
        public static double StepX => CellWidth  + Gutter;  // 92 px
        public static double StepY => CellHeight + Gutter;  // 92 px

        // 테두리 자석 흡착 반경 (px): 이 거리 안에 들어오면 테두리에 붙음
        public const double EdgeSnapRadius = 24.0;

        private const double AnimMs = 260.0;
        private const double TickMs = 1000.0 / 60;

        // ── 싱글턴 ──────────────────────────────────────────────────
        public static readonly WidgetGridManager Instance = new();
        private WidgetGridManager() { }

        // ── 내부 상태 ───────────────────────────────────────────────
        private readonly Dictionary<WidgetBase, GridEntry> _reg = new();
        private int _cols, _rows;

        // ── 초기화 ──────────────────────────────────────────────────

        public void Init()
        {
            var wa = SystemParameters.WorkArea;
            _cols = Math.Max(1, (int)((wa.Width  + Gutter) / StepX));
            _rows = Math.Max(1, (int)((wa.Height + Gutter) / StepY));
        }

        private void EnsureInit() { if (_cols == 0) Init(); }
        private int Cols { get { EnsureInit(); return _cols; } }
        private int Rows { get { EnsureInit(); return _rows; } }

        // ── 등록 / 해제 ─────────────────────────────────────────────

        public void Register(WidgetBase w, int cw, int ch)
        {
            EnsureInit();
            int gx = Clamp(ToGrid(w.Left, StepX), 0, Math.Max(0, Cols - cw));
            int gy = Clamp(ToGrid(w.Top,  StepY), 0, Math.Max(0, Rows - ch));
            _reg[w] = new GridEntry(gx, gy, cw, ch);
            w.Closed += (_, _) => _reg.Remove(w);
        }

        public void UpdateSize(WidgetBase w, int cw, int ch)
        {
            if (_reg.TryGetValue(w, out var e)) { e.CW = cw; e.CH = ch; }
        }

        public bool IsRegistered(WidgetBase w) => _reg.ContainsKey(w);

        // ── 실시간 테두리 자석 (드래그 중 MouseMove에서 호출) ───────

        /// <summary>
        /// 드래그 중 실시간 테두리 흡착 효과.
        ///
        /// EdgeSnapRadius 이내에 다른 위젯 테두리가 있으면
        /// Gutter 간격을 유지하며 정확히 붙는다.
        /// 흡착 대상이 없으면 (L, T)를 그대로 반환 (드래그 중 그리드 스냅은 없음).
        ///
        /// 수직/수평 근접 조건 (vertProx / horzProx):
        ///   상대 위젯과 같은 "줄"에 있을 때만 해당 축 테두리 스냅 적용.
        ///   너무 멀리 있는 위젯에 끌려가는 현상 방지.
        /// </summary>
        public (double L, double T) TryEdgeSnapLive(WidgetBase dragged, double L, double T)
            => EdgeSnapCore(dragged, L, T, gridFallback: false);

        // ── 드롭 처리 ───────────────────────────────────────────────

        /// <summary>
        /// 드래그 종료(MouseUp) 시 호출.
        ///
        /// 흐름:
        ///   1) 테두리 스냅 시도 → 없으면 그리드 스냅 (폴백)
        ///   2) 픽셀 좌표 → 격자 좌표 변환
        ///   3) 충돌·밀어내기 시뮬레이션 (메모리)
        ///   4) 전체 위젯 동시 애니메이션
        /// </summary>
        public void OnDrop(WidgetBase dragged, double dropL, double dropT)
        {
            if (!_reg.TryGetValue(dragged, out var di)) return;

            // 1) 테두리 스냅 우선, 없으면 그리드 스냅
            var (snapL, snapT) = EdgeSnapCore(dragged, dropL, dropT, gridFallback: true);

            // 2) 격자 좌표
            int tgx = Clamp(ToGrid(snapL, StepX), 0, Math.Max(0, Cols - di.CW));
            int tgy = Clamp(ToGrid(snapT, StepY), 0, Math.Max(0, Rows - di.CH));

            // 3) 진입 방향
            double dx = dropL - ToPixel(di.GX, StepX);
            double dy = dropT  - ToPixel(di.GY, StepY);

            // 4) 시뮬레이션 → 애니메이션
            foreach (var (w, gx, gy) in Simulate(dragged, di, tgx, tgy, dx, dy))
            {
                if (!_reg.TryGetValue(w, out var wi)) continue;
                wi.GX = gx;
                wi.GY = gy;
                AnimateTo(w, ToPixel(gx, StepX), ToPixel(gy, StepY));
            }
        }

        // ── 테두리 스냅 공통 로직 ───────────────────────────────────

        private (double L, double T) EdgeSnapCore(
            WidgetBase dragged, double L, double T, bool gridFallback)
        {
            double W = dragged.ActualWidth;
            double H = dragged.ActualHeight;

            double bestL = double.NaN, bestLDist = EdgeSnapRadius;
            double bestT = double.NaN, bestTDist = EdgeSnapRadius;

            foreach (var (w, e) in _reg)
            {
                if (w == dragged) continue;

                // 커밋된 격자 좌표 기준 (애니메이션 중간값 무시)
                double oL = ToPixel(e.GX, StepX);
                double oT = ToPixel(e.GY, StepY);
                double oW = w.ActualWidth;
                double oH = w.ActualHeight;

                // 수직 근접: 같은 가로줄 안에 있을 때만 좌우 테두리 흡착 적용
                bool vertProx = (T + H > oT - oH * 0.4)
                             && (T     < oT + oH + oH * 0.4);

                // 수평 근접: 같은 세로줄 안에 있을 때만 상하 테두리 흡착 적용
                bool horzProx = (L + W > oL - oW * 0.4)
                             && (L     < oL + oW + oW * 0.4);

                if (vertProx)
                {
                    // 드래그 오른쪽 끝 → 상대 왼쪽 끝에 Gutter 간격으로 붙기
                    double cand = oL - W - Gutter;
                    double dist = Math.Abs(L - cand);
                    if (dist < bestLDist) { bestL = cand; bestLDist = dist; }

                    // 드래그 왼쪽 끝 → 상대 오른쪽 끝에 Gutter 간격으로 붙기
                    cand = oL + oW + Gutter;
                    dist = Math.Abs(L - cand);
                    if (dist < bestLDist) { bestL = cand; bestLDist = dist; }
                }

                if (horzProx)
                {
                    // 드래그 아래 끝 → 상대 위 끝에 Gutter 간격으로 붙기
                    double cand = oT - H - Gutter;
                    double dist = Math.Abs(T - cand);
                    if (dist < bestTDist) { bestT = cand; bestTDist = dist; }

                    // 드래그 위 끝 → 상대 아래 끝에 Gutter 간격으로 붙기
                    cand = oT + oH + Gutter;
                    dist = Math.Abs(T - cand);
                    if (dist < bestTDist) { bestT = cand; bestTDist = dist; }
                }
            }

            return (
                double.IsNaN(bestL) ? (gridFallback ? GridSnap(L, StepX) : L) : bestL,
                double.IsNaN(bestT) ? (gridFallback ? GridSnap(T, StepY) : T) : bestT
            );
        }

        // ── 충돌·밀어내기 시뮬레이션 ───────────────────────────────

        /// <summary>
        /// [v2 핵심 수정]
        ///
        /// 구버전 버그: CanPlace에서 moved(skip) 집합의 위젯을 무시
        ///   → 두 위젯이 동일 셀을 목적지로 잡는 겹침 발생
        ///
        /// 수정: CanPlace는 virt를 그대로 확인. self만 제외.
        ///   이미 이동한 위젯의 새 위치가 virt에 반영돼 있으므로
        ///   후속 위젯은 그 위치를 점유된 것으로 정확히 인식.
        ///
        /// moved 집합은 루프 방지 목적으로만 사용 (CanPlace와 무관).
        /// </summary>
        private List<(WidgetBase, int, int)> Simulate(
            WidgetBase dragged, GridEntry di, int tgx, int tgy, double dx, double dy)
        {
            // 가상 격자 상태 — 값 복사 (원본 _reg 변경 없음)
            var virt = _reg.ToDictionary(
                kv => kv.Key,
                kv => (gx: kv.Value.GX, gy: kv.Value.GY,
                       cw: kv.Value.CW,  ch: kv.Value.CH));

            var result = new List<(WidgetBase, int, int)>();
            var moved  = new HashSet<WidgetBase>(); // 루프 방지만 담당
            var queue  = new Queue<WidgetBase>();

            // ── 드래그 위젯 먼저 배치 ──────────────────────────────
            virt[dragged] = (tgx, tgy, di.CW, di.CH);
            result.Add((dragged, tgx, tgy));
            moved.Add(dragged);

            // ── 초기 충돌 위젯 큐에 추가 ──────────────────────────
            var dir = CalcDir(dx, dy);
            foreach (var (w, v) in virt)
            {
                if (w == dragged) continue;
                if (Overlaps(tgx, tgy, di.CW, di.CH, v.gx, v.gy, v.cw, v.ch))
                    queue.Enqueue(w);
            }

            // ── BFS 연쇄 밀어내기 ──────────────────────────────────
            while (queue.Count > 0)
            {
                var w = queue.Dequeue();
                if (moved.Contains(w)) continue; // 루프 방지
                moved.Add(w);

                var v    = virt[w];
                // [수정] skip 없음 — virt로만 충돌 판단 (self만 제외)
                var dest = FindEmpty(v.gx, v.gy, v.cw, v.ch, virt, w, dir);
                if (!dest.HasValue) continue;

                // virt 즉시 갱신 → 다음 위젯이 이 위치를 점유됨으로 인식
                virt[w] = (dest.Value.gx, dest.Value.gy, v.cw, v.ch);
                result.Add((w, dest.Value.gx, dest.Value.gy));

                // 새 위치에서 추가 충돌 체크 (도미노 효과)
                foreach (var (w2, v2) in virt)
                {
                    if (moved.Contains(w2)) continue;
                    if (Overlaps(dest.Value.gx, dest.Value.gy, v.cw, v.ch,
                                 v2.gx, v2.gy, v2.cw, v2.ch))
                        queue.Enqueue(w2);
                }
            }

            return result;
        }

        // ── 빈 자리 탐색 (방향성 선형 스캔) ────────────────────────

        /// <summary>
        /// [v2 개선] BFS → 방향성 선형 탐색으로 교체.
        ///
        /// 구버전 BFS 문제:
        ///   4방향 동시 탐색 → 반대 방향이나 90도 방향으로 밀려나는 비직관적 결과
        ///
        /// 수정:
        ///   1) 밀어내기 방향으로 한 칸씩 이동하며 빈 자리 탐색
        ///   2) 없으면 수직 방향으로 ±1~3 오프셋 + 주 방향 탐색
        ///   3) 최후 수단: 전체 그리드 스캔
        ///
        /// 결과: 위젯이 드래그 진입 방향으로 자연스럽게 밀려남.
        /// </summary>
        private (int gx, int gy)? FindEmpty(
            int sx, int sy, int cw, int ch,
            Dictionary<WidgetBase, (int gx, int gy, int cw, int ch)> virt,
            WidgetBase self, PushDir dir)
        {
            var (ddx, ddy) = DirVec(dir);

            // 1) 주 방향으로 직선 탐색
            for (int step = 1; step <= Math.Max(Cols, Rows); step++)
            {
                int gx = sx + ddx * step;
                int gy = sy + ddy * step;
                if (OutOfBounds(gx, gy, cw, ch)) break;
                if (CanPlace(gx, gy, cw, ch, virt, self)) return (gx, gy);
            }

            // 2) 수직 방향 오프셋 1~3 + 주 방향 탐색
            foreach (var perpDir in Perp(dir))
            {
                var (pdx, pdy) = DirVec(perpDir);
                for (int pOffset = 1; pOffset <= 3; pOffset++)
                {
                    for (int step = 0; step <= Math.Max(Cols, Rows); step++)
                    {
                        int gx = sx + pdx * pOffset + ddx * step;
                        int gy = sy + pdy * pOffset + ddy * step;
                        if (OutOfBounds(gx, gy, cw, ch)) break;
                        if (CanPlace(gx, gy, cw, ch, virt, self)) return (gx, gy);
                    }
                }
            }

            // 3) 최후 수단: 좌→우, 위→아래 전체 스캔
            for (int gy2 = 0; gy2 <= Rows - ch; gy2++)
                for (int gx2 = 0; gx2 <= Cols - cw; gx2++)
                    if (CanPlace(gx2, gy2, cw, ch, virt, self)) return (gx2, gy2);

            return null;
        }

        /// <summary>
        /// [v2 수정] skip 매개변수 제거 — virt에서 self만 제외하고 모두 확인.
        /// 이미 이동된 위젯의 새 위치도 점유로 정확히 인식.
        /// </summary>
        private static bool CanPlace(
            int gx, int gy, int cw, int ch,
            Dictionary<WidgetBase, (int gx, int gy, int cw, int ch)> virt,
            WidgetBase self)
        {
            foreach (var (w, v) in virt)
            {
                if (w == self) continue;
                if (Overlaps(gx, gy, cw, ch, v.gx, v.gy, v.cw, v.ch)) return false;
            }
            return true;
        }

        // ── 유틸리티 ────────────────────────────────────────────────

        private static bool Overlaps(
            int ax, int ay, int aw, int ah,
            int bx, int by, int bw, int bh)
            => ax < bx + bw && ax + aw > bx
            && ay < by + bh && ay + ah > by;

        private bool OutOfBounds(int gx, int gy, int cw, int ch)
            => gx < 0 || gy < 0 || gx + cw > Cols || gy + ch > Rows;

        private static int    ToGrid   (double px,   double step) => (int)Math.Round(px / step);
        public  static double ToPixel  (int    g,    double step) => g * step;
        private static double GridSnap (double px,   double step) => Math.Round(px / step) * step;
        private static int    Clamp    (int v, int lo, int hi)    => Math.Max(lo, Math.Min(hi, v));

        private static PushDir CalcDir(double dx, double dy)
            => Math.Abs(dx) >= Math.Abs(dy)
                ? (dx >= 0 ? PushDir.Right : PushDir.Left)
                : (dy >= 0 ? PushDir.Down  : PushDir.Up);

        private static (int, int) DirVec(PushDir d) => d switch
        {
            PushDir.Right => ( 1,  0),
            PushDir.Left  => (-1,  0),
            PushDir.Down  => ( 0,  1),
            _             => ( 0, -1)
        };

        /// <summary>주 방향의 수직 방향 2개를 반환.</summary>
        private static IEnumerable<PushDir> Perp(PushDir d)
        {
            if (d == PushDir.Right || d == PushDir.Left)
            {
                yield return PushDir.Down;
                yield return PushDir.Up;
            }
            else
            {
                yield return PushDir.Right;
                yield return PushDir.Left;
            }
        }

        // ── 애니메이션 (DispatcherTimer + CircleEaseOut) ─────────────

        private static void AnimateTo(WidgetBase w, double tL, double tT)
        {
            double sL = w.Left, sT = w.Top, elapsed = 0;
            var timer = new System.Windows.Threading.DispatcherTimer
                { Interval = TimeSpan.FromMilliseconds(TickMs) };
            timer.Tick += (_, _) =>
            {
                elapsed += TickMs;
                double t     = Math.Min(elapsed / AnimMs, 1.0);
                double eased = Math.Sqrt(1.0 - (t - 1.0) * (t - 1.0)); // CircleEaseOut
                w.Left = sL + (tL - sL) * eased;
                w.Top  = sT + (tT - sT) * eased;
                if (t >= 1.0) { w.Left = tL; w.Top = tT; timer.Stop(); }
            };
            timer.Start();
        }
    }

    // ── 보조 타입 ─────────────────────────────────────────────────────

    internal sealed class GridEntry
    {
        public int GX { get; set; }
        public int GY { get; set; }
        public int CW { get; set; }
        public int CH { get; set; }
        public GridEntry(int gx, int gy, int cw, int ch)
            => (GX, GY, CW, CH) = (gx, gy, cw, ch);
    }

    internal enum PushDir { Right, Left, Down, Up }
}
