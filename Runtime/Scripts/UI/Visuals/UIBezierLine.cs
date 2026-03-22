using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace VRRecorder.UI {
    [RequireComponent(typeof(CanvasRenderer))]
    public class UIBezierLine : Graphic {
        public Vector2 startPoint;
        public Vector2 endPoint;
        public float thickness = 2f;
        public int segments = 20;

        protected override void OnPopulateMesh(VertexHelper vh) {
            vh.Clear();

            if(segments < 2) return;

            // Control points for an S-curve
            // Assuming startPoint is above and to the left of endPoint
            var p0 = startPoint;
            var p3 = endPoint;

            // For a Git branch look, we start vertically downward from the main timeline,
            // then curve into a horizontal path.
            // Since start is on the timeline and end is at the branch.
            // Control points:
            var p1 = new Vector2(p0.x, (p0.y + p3.y) / 2f);
            var p2 = new Vector2(p3.x, (p0.y + p3.y) / 2f);

            var path = new List<Vector2>();
            for(var i = 0; i <= segments; i++) {
                var t = i / (float)segments;
                path.Add(CalculateCubicBezierPoint(t, p0, p1, p2, p3));
            }

            for(var i = 0; i < path.Count - 1; i++) {
                DrawLineSegment(vh, path[i], path[i + 1]);
            }
        }

        private static Vector2 CalculateCubicBezierPoint(float t, Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3) {
            var u = 1f - t;
            var tt = t * t;
            var uu = u * u;
            var uuu = uu * u;
            var ttt = tt * t;

            var p = uuu * p0; // (1-t)^3 * p0
            p += 3f * uu * t * p1; // 3(1-t)^2 * t * p1
            p += 3f * u * tt * p2; // 3(1-t) * t^2 * p2
            p += ttt * p3; // t^3 * p3

            return p;
        }

        private void DrawLineSegment(VertexHelper vh, Vector2 start, Vector2 end) {
            var dir = (end - start).normalized;
            var normal = new Vector2(-dir.y, dir.x) * (thickness / 2f);

            var verts = new UIVertex[4];
            verts[0] = GetUIVertex(start - normal);
            verts[1] = GetUIVertex(start + normal);
            verts[2] = GetUIVertex(end + normal);
            verts[3] = GetUIVertex(end - normal);

            var startIndex = vh.currentVertCount;
            for(var i = 0; i < 4; i++) {
                vh.AddVert(verts[i]);
            }

            vh.AddTriangle(startIndex, startIndex + 1, startIndex + 2);
            vh.AddTriangle(startIndex + 2, startIndex + 3, startIndex);
        }

        private UIVertex GetUIVertex(Vector2 position) {
            var vert = UIVertex.simpleVert;
            vert.position = position;
            vert.color = color;
            return vert;
        }

        // To force mesh rebuild when properties change
        public void SetPoints(Vector2 start, Vector2 end) {
            startPoint = start;
            endPoint = end;
            SetVerticesDirty();
        }
    }
}