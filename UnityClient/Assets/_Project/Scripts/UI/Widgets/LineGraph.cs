using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Malang.UI
{
    /// <summary>
    /// uGUI 꺾은선 (치료사 화면 힘 곡선). 점은 RectTransform 안의 0–1 좌표.
    /// 선분마다 사각형 하나 + 이음매를 메우는 작은 사각형.
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public class LineGraph : MaskableGraphic
    {
        [SerializeField] private float thickness = 5f;

        private readonly List<Vector2> points = new List<Vector2>();

        public float Thickness
        {
            get { return thickness; }
            set
            {
                thickness = value;
                SetVerticesDirty();
            }
        }

        public void SetPoints(IList<Vector2> normalized)
        {
            points.Clear();
            if (normalized != null)
                points.AddRange(normalized);
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (points.Count < 2)
                return;

            Rect r = rectTransform.rect;
            float half = thickness * 0.5f;
            Color32 c = color;

            Vector2 prev = ToLocal(points[0], r);
            for (int i = 1; i < points.Count; i++)
            {
                Vector2 cur = ToLocal(points[i], r);
                Vector2 d = cur - prev;
                if (d.sqrMagnitude < 0.0001f)
                    continue;

                Vector2 n = new Vector2(-d.y, d.x).normalized * half;
                int start = vh.currentVertCount;
                vh.AddVert(prev - n, c, Vector2.zero);
                vh.AddVert(prev + n, c, Vector2.zero);
                vh.AddVert(cur + n, c, Vector2.zero);
                vh.AddVert(cur - n, c, Vector2.zero);
                vh.AddTriangle(start, start + 1, start + 2);
                vh.AddTriangle(start, start + 2, start + 3);

                // 이음매: 점 위에 작은 정사각형
                start = vh.currentVertCount;
                vh.AddVert(cur + new Vector2(-half, -half), c, Vector2.zero);
                vh.AddVert(cur + new Vector2(-half, half), c, Vector2.zero);
                vh.AddVert(cur + new Vector2(half, half), c, Vector2.zero);
                vh.AddVert(cur + new Vector2(half, -half), c, Vector2.zero);
                vh.AddTriangle(start, start + 1, start + 2);
                vh.AddTriangle(start, start + 2, start + 3);

                prev = cur;
            }
        }

        private static Vector2 ToLocal(Vector2 p, Rect r)
        {
            return new Vector2(r.xMin + p.x * r.width, r.yMin + p.y * r.height);
        }
    }
}
