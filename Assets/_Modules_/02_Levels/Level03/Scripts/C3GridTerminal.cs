using System;
using System.Collections.Generic;
using SDGAdventure.SharedPlayer;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace C3TreasurePuzzle
{
    [DefaultExecutionOrder(450)]
    public sealed class C3GridTerminal : C3Interactable
    {
        private C3DeviceState device;
        private GameObject display;
        private Font font;
        private Canvas surface;
        private GraphicRaycaster raycaster;
        private Camera eye;
        private RectTransform content;
        private Transform originalParent;
        private Vector3 startPosition, endPosition;
        private Quaternion startRotation, endRotation;
        private float startFov, blend;
        private bool leaving;
        private Action onClosed;
        private EventSystem events;
        private bool previousNavigation;
        private readonly List<Behaviour> suspended = new List<Behaviour>();
        private readonly List<Renderer> hiddenRenderers = new List<Renderer>();
        private static C3GridTerminal current;
        public static bool IsViewing => current;
        public bool Ready => current == this && !leaving && blend >= 1f;
        public Camera EventCamera => eye;

        private bool Powered => device && device.CanLeave;
        public override string DisplayName => "使用電網遊戲終端";
        public override bool CanInteract(GameObject actor) => Powered &&
            C3StoryV2Hooks.OpenTerminal != null && !C3PuzzleConsole.BlocksGameplayInputThisFrame;
        public override void Interact(GameObject actor)
        {
            if (CanInteract(actor)) C3StoryV2Hooks.OpenTerminal();
        }

        private void Start()
        {
            device=FindFirstObjectByType<C3DeviceState>();
            display=new GameObject("Powered screen",typeof(RectTransform),typeof(Canvas));
            var root=(RectTransform)display.transform;
            root.SetParent(transform,false);
            root.localPosition=new Vector3(0,0,-.207f);
            root.localScale=Vector3.one*.00225f;
            root.sizeDelta=new Vector2(960,540);
            display.GetComponent<Canvas>().renderMode=RenderMode.WorldSpace;
            font=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft JhengHei","Microsoft YaHei","Arial"},48);
            if (!font) font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var teal=new Color(.31f,.94f,.84f);
            Rect("Display glass",root,Vector2.zero,root.sizeDelta,new Color(.017f,.070f,.085f));
            TextLine(root,"FACTORY   /   GRID SIMULATOR",185,30,teal);
            TextLine(root,"工廠電網模擬終端",74,70,Color.white);
            Rect("Divider",root,Vector2.zero,new Vector2(810,4),teal);
            TextLine(root,"電壓校準     ／     管道導通     ／     分類供能",-66,32,teal);
            TextLine(root,"系統就緒　 ·　 對準螢幕互動",-175,34,Color.white);
            display.SetActive(Powered);

            var active = new GameObject("Interactive screen",typeof(RectTransform),typeof(Canvas),typeof(GraphicRaycaster));
            var face = (RectTransform)active.transform;
            face.SetParent(transform,false);
            face.localPosition=root.localPosition;
            face.sizeDelta=new Vector2(1600,900);
            face.localScale=root.localScale*(960f/1600f);
            surface=active.GetComponent<Canvas>();
            surface.renderMode=RenderMode.WorldSpace;
            raycaster=active.GetComponent<GraphicRaycaster>();
            Rect("Active glass",face,Vector2.zero,face.sizeDelta,new Color(.017f,.070f,.085f));
            active.SetActive(false);
        }

        private void Update()
        {
            if (display && display.activeSelf!=(Powered && (current!=this || leaving))) display.SetActive(Powered && (current!=this || leaving));
        }

        public bool BeginView(Camera camera, RectTransform panel, Action closed)
        {
            if (current || !Powered || !surface || !camera || !panel) return false;
            var face=(RectTransform)surface.transform;
            float halfHeight=face.TransformVector(Vector3.up*face.rect.height*.5f).magnitude;
            float extent=halfHeight*Mathf.Max(1f,(16f/9f)/camera.aspect);
            float distance=extent/(.83f*Mathf.Tan(camera.fieldOfView*.5f*Mathf.Deg2Rad));
            endPosition=face.position-face.forward*distance;
            endRotation=Quaternion.LookRotation(face.forward,face.up);
            startPosition=camera.transform.position;
            startRotation=camera.transform.rotation;
            var player=camera.GetComponentInParent<C3FirstPersonController>();
            Vector3 delta=endPosition-startPosition;
            if (delta.magnitude>.001f)
                foreach (var hit in Physics.SphereCastAll(startPosition,C3FactoryCameraClearance.NearPlaneRadius(camera),
                    delta.normalized,delta.magnitude,~0,QueryTriggerInteraction.Ignore))
                    if (!player || !hit.transform.IsChildOf(player.transform)) return false;

            current=this;
            eye=camera;
            startFov=eye.fieldOfView;
            content=panel;
            originalParent=panel.parent;
            onClosed=closed;
            blend=0;
            leaving=false;
            events=EventSystem.current;
            if (events)
            {
                previousNavigation=events.sendNavigationEvents;
                events.sendNavigationEvents=false;
            }
            surface.worldCamera=eye;
            raycaster.enabled=false;
            display.SetActive(false);
            surface.gameObject.SetActive(true);
            panel.SetParent(face,false);
            panel.anchoredPosition=Vector2.zero;
            Suspend(originalParent.GetComponent<Canvas>());
            var hud=FindFirstObjectByType<C3UiView>();
            if (hud) Suspend(hud.GetComponentInChildren<Canvas>());
            var sharedHud=FindFirstObjectByType<SDGAdventure.FrontEnd.SDGSharedLevelHUDRuntime>();
            if (sharedHud) Suspend(sharedHud.GetComponent<Canvas>());
            if (player)
            {
                Suspend(player.GetComponent<PlayerPerspectiveRig>());
                Suspend(player.GetComponent<C3FactoryCameraClearance>());
                Suspend(player.GetComponent<C3MovementCollisionProbe>());
                foreach (var r in player.GetComponentsInChildren<Renderer>(true))
                    if (!r.forceRenderingOff) { hiddenRenderers.Add(r); r.forceRenderingOff=true; }
            }
            return true;
        }

        private void Suspend(Behaviour component)
        {
            if (!component || !component.enabled) return;
            suspended.Add(component);
            component.enabled=false;
        }

        public void FitContent()
        {
            var bounds=((RectTransform)surface.transform).rect;
            content.localScale=Vector3.one*Mathf.Min(bounds.width/content.rect.width,bounds.height/content.rect.height);
        }

        public void LeaveView()
        {
            if (current!=this || leaving) return;
            leaving=true;
            raycaster.enabled=false;
            surface.gameObject.SetActive(false);
            display.SetActive(Powered);
        }

        private void LateUpdate()
        {
            if (current!=this) return;
            if (!eye || !content) { EndView(); return; }
            blend=Mathf.MoveTowards(blend,leaving?0f:1f,Time.unscaledDeltaTime/.65f);
            float t=Mathf.SmoothStep(0f,1f,blend);
            eye.transform.SetPositionAndRotation(Vector3.Lerp(startPosition,endPosition,t),
                Quaternion.Slerp(startRotation,endRotation,t));
            eye.fieldOfView=startFov;
            raycaster.enabled=Ready;
            if (leaving && blend<=0f) EndView();
        }

        public void EndView()
        {
            if (current!=this) return;
            current=null;
            if (eye) { eye.transform.SetPositionAndRotation(startPosition,startRotation); eye.fieldOfView=startFov; }
            if (content && originalParent)
            {
                content.gameObject.SetActive(false);
                content.SetParent(originalParent,false);
                content.localScale=Vector3.one;
                content.anchoredPosition=Vector2.zero;
            }
            if (surface) { surface.gameObject.SetActive(false); surface.worldCamera=null; }
            if (display) display.SetActive(Powered);
            foreach (var item in suspended) if (item) item.enabled=true;
            foreach (var r in hiddenRenderers) if (r) r.forceRenderingOff=false;
            suspended.Clear();
            hiddenRenderers.Clear();
            if (events) events.sendNavigationEvents=previousNavigation;
            events=null;
            content=null;
            eye=null;
            var callback=onClosed;
            onClosed=null;
            callback?.Invoke();
        }

        private void OnDisable() => EndView();

        private static void Rect(string name,Transform parent,Vector2 at,Vector2 size,Color color)
        {
            var image=new GameObject(name,typeof(RectTransform),typeof(Image)).GetComponent<Image>();
            image.transform.SetParent(parent,false);
            image.rectTransform.anchoredPosition=at;
            image.rectTransform.sizeDelta=size;
            image.color=color;
            image.raycastTarget=false;
        }

        private void TextLine(Transform parent,string caption,int y,int size,Color color)
        {
            var line=new GameObject(caption,typeof(RectTransform),typeof(Text)).GetComponent<Text>();
            line.transform.SetParent(parent,false);
            line.rectTransform.sizeDelta=new Vector2(920,90);
            line.rectTransform.anchoredPosition=new Vector2(0,y);
            line.font=font; line.fontSize=size; line.color=color; line.text=caption;
            line.alignment=TextAnchor.MiddleCenter; line.raycastTarget=false;
        }
    }
}
