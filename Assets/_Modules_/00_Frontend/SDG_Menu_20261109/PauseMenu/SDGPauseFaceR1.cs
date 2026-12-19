using UnityEngine;
using UnityEngine.Sprites;
using UnityEngine.UI;

namespace SDGAdventure.FrontEnd
{
    // The supplied gold texture has a separate corner tab. Sample its continuous
    // interior and fit the mesh to the centre of the 1024 x 150 Frame strokes.
    public sealed class SDGPauseFaceR1 : Image
    {
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (!sprite) return;
            Rect rect = GetPixelAdjustedRect();
            Vector4 uv = DataUtility.GetOuterUV(sprite);

            void Point(float x, float y)
            {
                float u = x / 1024f;
                float v = 1 - y / 150f;
                var position = new Vector3(rect.x + rect.width * u, rect.y + rect.height * v);
                var texture = new Vector2(Mathf.Lerp(uv.x, uv.z, .02f + .90f * u),
                    Mathf.Lerp(uv.y, uv.w, .025f + .95f * v));
                mesh.AddVert(position, color, texture);
            }

            Point(4, 19);
            Point(19, 4);
            Point(1020, 4);
            Point(1020, 97);
            Point(970, 146);
            Point(19, 146);
            Point(4, 131);
            for (int i = 1; i < 6; i++) mesh.AddTriangle(0, i, i + 1);
        }
    }
}
