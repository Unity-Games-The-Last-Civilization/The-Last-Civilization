using UnityEngine;
using UnityEngine.UI;

namespace SDGAdventure.FrontEnd
{
    // Letter spacing for single-line Legacy Text without inserting spaces into the credits.
    [RequireComponent(typeof(Text))]
    public sealed class SDGCreditsTrackingR1 : BaseMeshEffect
    {
        public float spacing;

        public override void ModifyMesh(VertexHelper vertices)
        {
            if (!IsActive()) return;
            int count = vertices.currentVertCount;
            bool centered = ((Text)graphic).alignment == TextAnchor.MiddleCenter;
            float origin = centered ? (count / 4 - 1) * .5f : 0;
            var vertex = new UIVertex();
            for (int i = 0; i < count; i++)
            {
                vertices.PopulateUIVertex(ref vertex, i);
                vertex.position.x += (i / 4 - origin) * spacing;
                vertices.SetUIVertex(vertex, i);
            }
        }
    }
}
