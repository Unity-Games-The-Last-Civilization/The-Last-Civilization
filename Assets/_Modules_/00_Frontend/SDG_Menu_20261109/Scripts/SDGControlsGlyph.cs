using UnityEngine;
using UnityEngine.UI;

namespace SDGAdventure.FrontEnd
{
    // Controls-only pictograms. Same 32-unit optical grid and stroke throughout.
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class SDGControlsGlyph : MaskableGraphic
    {
        string action;
        public void Set(string value)
        {
            raycastTarget = false;
            action = value;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (string.IsNullOrEmpty(action)) return;
            void Line(float x, float y, float u, float v, float thickness = 2.4f)
            {
                var a = new Vector2(x,-y);
                var b = new Vector2(u,-v);
                var normal = Vector2.Perpendicular(b-a).normalized;
                var d = normal * (thickness * .5f - .4f);
                int n = mesh.currentVertCount;
                mesh.AddVert(a+d,color,Vector2.zero);
                mesh.AddVert(b+d,color,Vector2.zero);
                mesh.AddVert(b-d,color,Vector2.zero);
                mesh.AddVert(a-d,color,Vector2.zero);
                mesh.AddTriangle(n,n+1,n+2);
                mesh.AddTriangle(n,n+2,n+3);
                // Feather the long edges so diagonals remain legible at 720p.
                var edge = d + normal * .95f;
                mesh.AddVert(a+edge,Color.clear,Vector2.zero);
                mesh.AddVert(b+edge,Color.clear,Vector2.zero);
                mesh.AddVert(b-edge,Color.clear,Vector2.zero);
                mesh.AddVert(a-edge,Color.clear,Vector2.zero);
                mesh.AddTriangle(n+4,n+5,n+1); mesh.AddTriangle(n+4,n+1,n);
                mesh.AddTriangle(n+3,n+2,n+6); mesh.AddTriangle(n+3,n+6,n+7);
            }
            void Box(float x,float y,float w,float h)
            {
                Line(x,y,x+w,y); Line(x+w,y,x+w,y+h);
                Line(x+w,y+h,x,y+h); Line(x,y+h,x,y);
            }
            void Circle(float x,float y,float r,float t=2.5f)
            {
                for(int i=0;i<24;i++)
                {
                    float a=i*Mathf.PI/12, b=(i+1)*Mathf.PI/12;
                    Line(x+r*Mathf.Cos(a),y+r*Mathf.Sin(a),x+r*Mathf.Cos(b),y+r*Mathf.Sin(b),t);
                }
            }
            switch(action)
            {
                case "Fire":
                    Circle(16,16,11); Circle(16,16,1);
                    Line(1,16,9,16); Line(23,16,31,16); Line(16,1,16,9); Line(16,23,16,31); break;
                case "Invert":
                    Line(16,3,16,29);
                    foreach(int x in new[]{9,23}) { Line(x,10,16,3); Line(x,22,16,29); } break;
                case "Move":
                    for(int i=0;i<4;i++)
                    {
                        int x=i==0?12:2+(i-1)*10, y=i==0?5:17;
                        Box(x,y,8,9);
                        Line(x+4,y+3,x+4,y+6);
                    }
                    break;
                case "Interact":
                    for(int i=0;i<4;i++) Line(9+i*5,Mathf.Abs(i-1)*2+2,9+i*5,19,3.5f);
                    Line(7,16,26,16,5); Line(8,20,25,20,6); Line(10,24,23,24,5);
                    Line(12,28,22,28,4); Line(3,13,11,24,4); break;
                case "Jump":
                    Circle(22,5,2,3); Line(18,9,13,17,5);
                    Line(18,9,10,9,3); Line(10,9,6,14,3); Line(17,10,23,14,3); Line(23,14,30,9,3);
                    Line(13,17,23,18,4); Line(22,18,25,26,4); Line(14,17,10,24,4); Line(10,24,2,26,4); break;
                case "TaskList":
                    Box(6,5,20,24); Line(11,4,21,4,5);
                    for(int y=11;y<25;y+=6) Line(10,y,22,y); break;
                case "Pause": Line(10,4,10,28,6); Line(22,4,22,28,6); break;
                case "ScanAim":
                    foreach(int x in new[]{3,29}) foreach(int y in new[]{3,29})
                    { Line(x,y,x+(x==3?8:-8),y); Line(x,y,x,y+(y==3?8:-8)); }
                    Line(16,8,8,22); Line(8,22,23,22); Line(23,22,16,8); Line(3,16,29,16); break;
                case "Prone":
                    Circle(26,16,2,3); Line(3,22,12,18,4); Line(12,18,22,21,5); Line(21,22,31,22,3); break;
                case "LeanLeft": case "LeanRight":
                    int f=action=="LeanLeft"?-1:1;
                    Circle(16+f*8,8,3,4); Line(16+f*6,14,16-f*2,28,6); Line(16-f*10,3,16-f*10,29,3); break;
                case "Headlamp":
                    Circle(16,18,8,3); Line(2,18,8,18,5); Line(24,18,30,18,5);
                    Line(16,6,16,1); Line(6,10,2,5); Line(26,10,30,5); break;
                case "Drop":
                    Line(16,2,16,21,3); Line(8,13,16,21,3); Line(24,13,16,21,3); Line(4,27,28,27,4); break;
                default:
                    if(action=="Inventory")
                    {
                        Box(12,3,8,5); Box(6,8,20,21); Box(10,18,12,10);
                        Line(3,16,3,26,3); Line(29,16,29,26,3); Line(16,10,16,15,3);
                    }
                    else if(action.StartsWith("Slot"))
                    {
                        Box(3,6,26,20);
                        Line(3,12,29,12); Line(16,12,16,17,4);
                    }
                    break;
            }
        }
    }
}
