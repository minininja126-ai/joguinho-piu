using System;
using System.Collections.Generic;
using Kinesis.Core;
using UnityEngine;
using UnityEngine.UI;
using M = Kinesis.UI.UIStyleKit.Mineral;

namespace Kinesis.UI
{
    internal sealed class ProgressLayout : MonoBehaviour
    {
        private RectTransform page;
        internal void Bind(RectTransform content)
        {
            page = content;
            OnRectTransformDimensionsChange();
        }

        private void OnRectTransformDimensionsChange()
        {
            if (page == null) return;
            var size = ((RectTransform)transform).rect.size;
            page.localScale = Vector3.one * Mathf.Min(size.x / 1696, size.y / 1032);
        }
    }

    // The unit of the window is an observed opening, not a day or a row.
    internal sealed class OpeningWindow
    {
        internal sealed class Column
        {
            internal int first, last;
            internal readonly List<RetentionProbeRecord> flick = new List<RetentionProbeRecord>();
            internal readonly List<RetentionProbeRecord> tracking = new List<RetentionProbeRecord>();
            internal string Name => first == last ? first.ToString() : first + "–" + last;
            internal bool Gap => flick.Count + tracking.Count == 0;
            internal List<RetentionProbeRecord> Records(int band) => band == 1 ? tracking : flick;
        }

        internal readonly List<Column> columns = new List<Column>();
        internal readonly int[] n = new int[3];
        internal readonly float[] last = new float[3];
        internal int observed, outside, invalid;
        internal float ceiling = 1;
        internal bool sparse;
        internal static bool Valid(float x) => !float.IsNaN(x) && !float.IsInfinity(x);
        internal static float Value(RetentionProbeRecord r, int band)
        {
            float v = band == 0 ? r.accuracy : r.value;
            return Valid(v) && v >= 0 && (band == 2 || v <= 1) ? v : float.NaN;
        }

        internal OpeningWindow(List<RetentionProbeRecord> flick, List<RetentionProbeRecord> tracking)
        {
            var keys = new SortedSet<int>();
            void Read(List<RetentionProbeRecord> source)
            {
                if (source == null) return;
                foreach (var r in source)
                {
                    if (r == null || r.sessionIndex < 0) { invalid++; continue; }
                    keys.Add(r.sessionIndex);
                    if (keys.Count > 30) keys.Remove(keys.Min);
                }
            }
            Read(flick);
            Read(tracking);
            observed = keys.Count;
            var byIndex = new Dictionary<int, Column>();
            foreach (int index in keys)
            {
                if (columns.Count > 0)
                {
                    int prev = columns[columns.Count - 1].last;
                    if ((long)index - prev > 1)
                        columns.Add(new Column { first = prev + 1, last = index - 1 });
                }
                var col = new Column { first = index, last = index };
                columns.Add(col);
                byIndex.Add(index, col);
            }
            void Add(List<RetentionProbeRecord> source, int band)
            {
                if (source == null) return;
                foreach (var r in source)
                {
                    if (r == null || r.sessionIndex < 0) continue;
                    if (!byIndex.TryGetValue(r.sessionIndex, out var col)) { outside++; continue; }
                    col.Records(band).Add(r);
                    if (!Valid(Value(r, band)) || (band == 0 && !Valid(Value(r, 2)))) invalid++;
                }
            }
            Add(flick, 0);
            Add(tracking, 1);
            foreach (var col in columns)
            for (int b = 0; b < 3; b++)
            {
                var rows = col.Records(b);
                if (rows.Count != 1) sparse = true;
                foreach (var r in rows)
                {
                    float v = Value(r, b);
                    if (!Valid(v)) { sparse = true; continue; }
                    n[b]++;
                    last[b] = v;
                    if (b == 2) ceiling = Mathf.Max(ceiling, Mathf.Ceil(v));
                }
            }
        }

        internal float X(int index) => columns.Count < 2 ? .5f : index / (columns.Count - 1f);
        internal bool Join(int index, int band)
        {
            if (index <= 0) return false;
            var a = columns[index - 1].Records(band);
            var b = columns[index].Records(band);
            return a.Count == 1 && b.Count == 1 && (long)b[0].sessionIndex - a[0].sessionIndex == 1
                && Valid(Value(a[0], band)) && Valid(Value(b[0], band));
        }
    }

    // Both components were projected on the movement basis and divided by straightDist.
    // Fit once in local UI units. The moving cursors use this exact same map.
    internal struct ReplayMap
    {
        double cx, cy, scale;
        internal Vector2 Point(float x, float y) => new Vector2((float)((x - cx) * scale), (float)((y - cy) * scale));
        internal static ReplayMap Fit(List<FlickTraceRecord> traces, int focus, Vector2 size)
        {
            double left = 0, right = 1, bottom = -.06, top = .06;
            for (int i = 0; i < traces.Count; i++)
            {
                if (focus >= 0 && focus != i) continue;
                var tr = traces[i];
                for (int k = 0; k < tr.xs.Count; k++)
                {
                    left = Math.Min(left, tr.xs[k]);
                    right = Math.Max(right, tr.xs[k]);
                    bottom = Math.Min(bottom, tr.ys[k]);
                    top = Math.Max(top, tr.ys[k]);
                }
            }
            return new ReplayMap {
                cx = (left + right) / 2, cy = (top + bottom) / 2,
                scale = Math.Min((size.x - 112) / (right - left), (size.y - 80) / (top - bottom))
            };
        }
    }

    // Static geometry only. Playback changes two RectTransforms and the phase indicator.
    public sealed class ChartRenderer : MaskableGraphic
    {
        OpeningWindow window;
        List<FlickTraceRecord> traces;
        int focus;
        float[] modelX, modelY;
        internal ReplayMap map;
        internal static Color BandColor(int band) => band == 1 ? M.Warning : band == 2 ? M.Ink : M.Action;

        internal void History(OpeningWindow data)
        {
            window = data;
            SetVerticesDirty();
        }

        internal static bool Usable(FlickTraceRecord t)
        {
            if (t?.xs == null || t.ys == null || t.xs.Count < 2 || t.xs.Count != t.ys.Count ||
                !OpeningWindow.Valid(t.overshootDeg) || !OpeningWindow.Valid(t.pathEfficiency)) return false;
            for (int i = 0; i < t.xs.Count; i++)
                if (!OpeningWindow.Valid(t.xs[i]) || !OpeningWindow.Valid(t.ys[i])) return false;
            return true;
        }

        internal void Replay(List<FlickTraceRecord> source, int selected)
        {
            traces = source;
            focus = selected;
            map = ReplayMap.Fit(source, focus, rectTransform.rect.size);
            if (source.Count > 0)
                MistakeReplayEngine.BuildHumanCorrectedPath(focus < 0 ? null : source[focus], 48, out modelX, out modelY);
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (window != null) Plot(vh);
            else if (traces != null && traces.Count > 0) Path(vh);
        }

        static void Quad(VertexHelper v, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color color)
        {
            int start = v.currentVertCount;
            v.AddVert(a, color, Vector2.zero);
            v.AddVert(b, color, Vector2.zero);
            v.AddVert(c, color, Vector2.zero);
            v.AddVert(d, color, Vector2.zero);
            v.AddTriangle(start, start + 1, start + 2);
            v.AddTriangle(start, start + 2, start + 3);
        }

        static void Line(VertexHelper v, Vector2 a, Vector2 b, float width, Color color)
        {
            var dir = (b - a).normalized;
            var normal = new Vector2(-dir.y, dir.x);
            var n = normal * (width * .5f);
            if (width < 2.5f)
            {
                Quad(v, a - n, a + n, b + n, b - n, color);
                return;
            }
            // A soft one-pixel edge keeps diagonals legible on a scaled canvas.
            var edge = normal * .75f;
            Color clear = color;
            clear.a = 0;
            int i = v.currentVertCount;
            void Pair(Vector2 offset, Color tint)
            {
                v.AddVert(a + offset, tint, Vector2.zero);
                v.AddVert(b + offset, tint, Vector2.zero);
            }
            Pair(-n - edge, clear);
            Pair(-n + edge, color);
            Pair(n - edge, color);
            Pair(n + edge, clear);
            for (int j = i; j < i + 6; j += 2)
            {
                v.AddTriangle(j, j + 1, j + 2);
                v.AddTriangle(j + 2, j + 1, j + 3);
            }
        }

        static void Mark(VertexHelper v, Vector2 p, float radius, int kind, Color color, float hole = 0)
        {
            if (kind == 1)
            {
                Quad(v, p + Vector2.left * radius, p + Vector2.up * radius,
                    p + Vector2.right * radius, p + Vector2.down * radius, color);
                return;
            }
            if (kind == 2)
            {
                var a = new Vector2(radius, radius);
                var b = new Vector2(-radius, radius);
                Quad(v, p - a, p + b, p + a, p - b, color);
                return;
            }
            int count = radius > 10 ? 36 : 12;
            Vector2 prev = Vector2.right;
            for (int i = 1; i <= count; i++)
            {
                float angle = Mathf.PI * 2 * i / count;
                var next = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                Quad(v, p + prev * radius, p + next * radius, p + next * hole, p + prev * hole, color);
                prev = next;
            }
        }

        void Plot(VertexHelper v)
        {
            Rect r = rectTransform.rect;
            for (int b = 0; b < 3; b++)
            {
                float bottom = r.yMax - 112 - 184 * b;
                float max = b == 2 ? window.ceiling : 1;
                Color tint = BandColor(b);
                for (int j = 0; j < 3; j++)
                {
                    float y = bottom + j * 56;
                    Line(v, new Vector2(r.xMin, y), new Vector2(r.xMax, y), j == 0 ? 2 : 1, M.Divider);
                }
                Vector2 prev = default;
                for (int i = 0; i < window.columns.Count; i++)
                {
                    float x = r.xMin + window.X(i) * r.width;
                    var rows = window.columns[i].Records(b);
                    bool any = false;
                    foreach (var row in rows)
                    {
                        float value = OpeningWindow.Value(row, b);
                        if (!OpeningWindow.Valid(value)) continue;
                        any = true;
                        var pt = new Vector2(x, bottom + value / max * 112);
                        if (window.Join(i, b)) Line(v, prev, pt, 3, tint);
                        Mark(v, pt, b == 1 ? 9 : 6, b, tint);
                        prev = pt;
                    }
                    if (any) continue;
                    var mid = new Vector2(x, bottom + 56);
                    var d = new Vector2(5, 5);
                    Line(v, mid - d, mid + d, 2, M.Quiet);
                    d.y = -5;
                    Line(v, mid - d, mid + d, 2, M.Quiet);
                }
            }
        }

        void Path(VertexHelper v)
        {
            Rect r = rectTransform.rect;
            for (int i = 1; i < 10; i++)
            {
                float x = r.xMin + r.width * i / 10;
                Line(v, new Vector2(x, r.yMin), new Vector2(x, r.yMax), 1, M.Divider);
            }
            for (int i = 1; i < 4; i++)
            {
                float y = r.yMin + r.height * i / 4;
                Line(v, new Vector2(r.xMin, y), new Vector2(r.xMax, y), 1, M.Divider);
            }
            Vector2 start = map.Point(0, 0), target = map.Point(1, 0);
            Line(v, start, target, 2, M.Edge);
            Mark(v, target, 22, 0, M.Warning, 19);
            Mark(v, target, 4, 0, M.Warning);
            Mark(v, start, 7, 2, M.Quiet);
            for (int j = 0; j < traces.Count; j++)
            {
                if (focus >= 0 && j != focus) continue;
                var t = traces[j];
                Color c = M.Action;
                if (focus < 0) c.a = .55f;
                Vector2 P(int i) => map.Point(t.xs[i], t.ys[i]);
                for (int k = 1; k < t.xs.Count; k++) Line(v, P(k - 1), P(k), focus < 0 ? 2 : 4, c);
                if (t.stopPointIndex >= 0 && t.stopPointIndex < t.xs.Count)
                    Mark(v, P(t.stopPointIndex), 9, 1, M.Ink);
            }
            for (int i = 1; i < modelX.Length; i++)
                if (i % 3 != 0)
                    Line(v, map.Point(modelX[i - 1], modelY[i - 1]), map.Point(modelX[i], modelY[i]), 3, M.Warning);
        }
    }
}
