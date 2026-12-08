using System.Collections.Generic;
using UnityEngine;

namespace PoFootball.Views
{
    /// <summary>
    /// Shared dynamic overlay mesh/renderer factory and quad/segment geometry builder.
    /// Eliminates duplicated MeshFilter/MeshRenderer/Sprites-Default boilerplate across
    /// presentation overlays while guaranteeing zero-GC per-frame vertex uploads.
    /// </summary>
    internal static class Systems_OverlayMeshFactory
    {
        public static void CreateDynamicLayer(
            Transform parent,
            string hostName,
            string meshName,
            int sortingOrder,
            out Mesh mesh,
            out MeshRenderer renderer,
            out Material material,
            string preferredShader = null)
        {
            GameObject host = new GameObject(hostName);
            host.transform.SetParent(parent, false);

            mesh = new Mesh { name = meshName };
            mesh.MarkDynamic();
            host.AddComponent<MeshFilter>().sharedMesh = mesh;

            renderer = host.AddComponent<MeshRenderer>();
            material = CreateFallbackMaterial(preferredShader);
            renderer.sharedMaterial = material;
            renderer.sortingOrder = sortingOrder;
        }

        public static Material CreateFallbackMaterial(string preferredShader = null)
        {
            Shader shader = !string.IsNullOrEmpty(preferredShader) ? Shader.Find(preferredShader) : null;
            if (shader == null)
            {
                shader = Shader.Find("Sprites/Default");
            }

            if (shader == null)
            {
                shader = Shader.Find("Hidden/Internal-Colored");
            }

            return new Material(shader);
        }

        public static void AppendSegment(
            List<Vector3> verts,
            List<Color> cols,
            List<int> tris,
            Vector2 start,
            Vector2 end,
            float halfWidth,
            float layerZ,
            Color color)
        {
            AppendTaperedQuad(verts, cols, tris, start, end, halfWidth, halfWidth, layerZ, color, color);
        }

        public static void AppendTaperedQuad(
            List<Vector3> verts,
            List<Color> cols,
            List<int> tris,
            Vector2 start,
            Vector2 end,
            float startHalfWidth,
            float endHalfWidth,
            float layerZ,
            Color startColor,
            Color endColor)
        {
            Vector2 dir = end - start;
            if (dir.sqrMagnitude < 1e-5f)
            {
                dir = Vector2.up;
            }
            else
            {
                dir.Normalize();
            }

            Vector2 perp = new Vector2(-dir.y, dir.x);
            int baseVertex = verts.Count;

            verts.Add(new Vector3(start.x - (perp.x * startHalfWidth), start.y - (perp.y * startHalfWidth), layerZ));
            verts.Add(new Vector3(start.x + (perp.x * startHalfWidth), start.y + (perp.y * startHalfWidth), layerZ));
            verts.Add(new Vector3(end.x + (perp.x * endHalfWidth), end.y + (perp.y * endHalfWidth), layerZ));
            verts.Add(new Vector3(end.x - (perp.x * endHalfWidth), end.y - (perp.y * endHalfWidth), layerZ));

            cols.Add(startColor);
            cols.Add(startColor);
            cols.Add(endColor);
            cols.Add(endColor);

            tris.Add(baseVertex);
            tris.Add(baseVertex + 2);
            tris.Add(baseVertex + 1);
            tris.Add(baseVertex);
            tris.Add(baseVertex + 3);
            tris.Add(baseVertex + 2);
        }

        public static void FlushMesh(
            Mesh mesh,
            MeshRenderer renderer,
            List<Vector3> verts,
            List<Color> cols,
            List<int> tris)
        {
            bool hasGeometry = verts.Count > 0;
            renderer.enabled = hasGeometry;
            if (!hasGeometry)
            {
                return;
            }

            mesh.Clear();
            mesh.SetVertices(verts);
            mesh.SetColors(cols);
            mesh.SetTriangles(tris, 0);
        }
    }
}
