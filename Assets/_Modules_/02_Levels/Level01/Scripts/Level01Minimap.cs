using System.Collections.Generic;
using SDGAdventure.SharedPlayer;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Level01 Area-1 tactical minimap with real-time player position, facing cone,
/// and recent 3 trilateration scan circles (centered at each scan position with
/// radius equal to the recorded XZ distance to the active target).
/// Automatically hides once the battery is inserted into DoorInteraction.
/// Uses a one-shot top-down map capture destroyed immediately on Start so
/// activeCameras remains strictly 1 at runtime.
/// </summary>
public sealed class Level01Minimap : MonoBehaviour
{
    private const int MapResolution = 512;

    // Area 1 (siteA / trash courtyard) square bounds:
    // trash covers X=[0,25], Z=[-25,0]; ABDoor is at (12.478, 0.3); DoorController at (8.75, -0.66).
    private readonly Vector2 mapCenterXZ = new Vector2(12.5f, -12.5f);
    private const float MapWorldSize = 31f;

    public static readonly Color[] ScanRingColors =
    {
        new Color(0.22f, 0.91f, 1.00f, 1.0f), // Scan 1: Electric Cyan
        new Color(0.30f, 0.96f, 0.68f, 1.0f), // Scan 2: Mint Emerald
        new Color(1.00f, 0.76f, 0.25f, 1.0f)  // Scan 3: Warm Amber
    };

    private TreasureDetector detector;
    private scanball scanner;
    private DoorInteraction doorInteraction;
    private Transform playerTransform;
    private Level01UiSpriteFactory sprites;

    private RectTransform mapViewport;
    private CanvasGroup hideGroup;
    private GameObject hideRoot;

    private Texture2D mapBackgroundTex;
    private Texture2D circlesOverlayTex;
    private Color32[] circlePixels;
    private byte[] circleOverlapCounts;

    private RectTransform playerMarker;
    private RectTransform fovConeMarker;
    private RectTransform pingRingMarker;
    private Image pingRingImage;
    private RectTransform gateMarker;
    private Image gateMarkerImage;
    private RectTransform consoleMarker;
    private Image consoleMarkerImage;
    private RectTransform consolePulseMarker;
    private Image consolePulseImage;

    private bool isHiddenAfterBattery;
    private float hideFadeAlpha = 1f;
    private Camera cachedMainCamera;
    private Vector2 lastPlayerMarkerPos = new Vector2(float.NaN, float.NaN);
    private float lastPlayerYawAngle = float.NaN;
    private int lastReadyForBatteryState = -1;
    private int lastDoorOpenState = -1;

    public bool IsHiddenAfterBattery => isHiddenAfterBattery;

    public void Initialize(
        RectTransform viewport,
        GameObject sectionRoot,
        CanvasGroup sectionCanvasGroup,
        TreasureDetector treasureDetector,
        scanball scanBall,
        DoorInteraction door,
        Transform player,
        Level01UiSpriteFactory spriteFactory)
    {
        mapViewport = viewport;
        hideRoot = sectionRoot;
        hideGroup = sectionCanvasGroup;
        detector = treasureDetector;
        scanner = scanBall;
        doorInteraction = door;
        playerTransform = player;
        sprites = spriteFactory;

        BuildMapLayers();

        if (detector != null)
        {
            detector.ScanRecordsChanged += RedrawTrilaterationCircles;
            detector.ProgressChanged += RedrawTrilaterationCircles;
        }
        if (doorInteraction != null)
        {
            doorInteraction.BatteryInserted += OnBatteryInserted;
            if (doorInteraction.IsBatteryInserted)
            {
                OnBatteryInserted();
            }
        }

        RedrawTrilaterationCircles();
    }

    private void BuildMapLayers()
    {
        // 1. Static Area 1 top-down map background (captured once, camera immediately destroyed)
        mapBackgroundTex = CaptureArea1MapTexture();
        RawImage bgImage = CreateChild<RawImage>("MapBackground", mapViewport);
        StretchFull(bgImage.rectTransform);
        bgImage.texture = mapBackgroundTex;
        bgImage.raycastTarget = false;

        // 2. Trilateration scan circles procedural overlay
        circlesOverlayTex = new Texture2D(MapResolution, MapResolution, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        circlePixels = new Color32[MapResolution * MapResolution];
        circleOverlapCounts = new byte[MapResolution * MapResolution];
        ClearOverlayBuffer();

        RawImage circlesImage = CreateChild<RawImage>("TrilaterationCircles", mapViewport);
        StretchFull(circlesImage.rectTransform);
        circlesImage.texture = circlesOverlayTex;
        circlesImage.raycastTarget = false;

        // 3. Animated live radar ping ring when right-click scanning
        pingRingImage = CreateChild<Image>("ActiveScanPing", mapViewport);
        pingRingImage.sprite = sprites.RadialRing;
        pingRingImage.color = new Color(0.32f, 0.92f, 1f, 0f);
        pingRingImage.raycastTarget = false;
        pingRingMarker = pingRingImage.rectTransform;
        pingRingMarker.anchorMin = pingRingMarker.anchorMax = new Vector2(0.5f, 0.5f);
        pingRingMarker.sizeDelta = Vector2.zero;

        // 4. Static landmarks: North Exit Gate (ABDoor) & Battery Console (DoorController)
        if (doorInteraction != null)
        {
            if (doorInteraction.doorObject != null)
            {
                gateMarkerImage = CreateChild<Image>("ExitGateMarker", mapViewport);
                gateMarkerImage.sprite = sprites.GateIcon;
                gateMarkerImage.color = new Color(0.55f, 0.85f, 1f, 0.9f);
                gateMarkerImage.raycastTarget = false;
                gateMarker = gateMarkerImage.rectTransform;
                gateMarker.anchorMin = gateMarker.anchorMax = new Vector2(0.5f, 0.5f);
                gateMarker.sizeDelta = new Vector2(24f, 16f);
                gateMarker.anchoredPosition = WorldToMapLocal(doorInteraction.doorObject.position);
            }

            consolePulseImage = CreateChild<Image>("ConsolePulseBeacon", mapViewport);
            consolePulseImage.sprite = sprites.RadialRing;
            consolePulseImage.color = new Color(1f, 0.78f, 0.25f, 0f);
            consolePulseImage.raycastTarget = false;
            consolePulseMarker = consolePulseImage.rectTransform;
            consolePulseMarker.anchorMin = consolePulseMarker.anchorMax = new Vector2(0.5f, 0.5f);
            consolePulseMarker.sizeDelta = new Vector2(22f, 22f);
            consolePulseMarker.anchoredPosition = WorldToMapLocal(doorInteraction.transform.position);

            consoleMarkerImage = CreateChild<Image>("BatteryConsoleMarker", mapViewport);
            consoleMarkerImage.sprite = sprites.BatteryIcon;
            consoleMarkerImage.color = new Color(0.75f, 0.86f, 0.96f, 0.88f);
            consoleMarkerImage.raycastTarget = false;
            consoleMarker = consoleMarkerImage.rectTransform;
            consoleMarker.anchorMin = consoleMarker.anchorMax = new Vector2(0.5f, 0.5f);
            consoleMarker.sizeDelta = new Vector2(18f, 18f);
            consoleMarker.anchoredPosition = WorldToMapLocal(doorInteraction.transform.position);
        }

        // 5. Player facing FOV cone + real-time directional arrow
        Image fovImg = CreateChild<Image>("PlayerFovCone", mapViewport);
        fovImg.sprite = sprites.FovCone;
        fovImg.color = new Color(0.32f, 0.90f, 1.0f, 0.36f);
        fovImg.raycastTarget = false;
        fovConeMarker = fovImg.rectTransform;
        fovConeMarker.anchorMin = fovConeMarker.anchorMax = new Vector2(0.5f, 0.5f);
        fovConeMarker.sizeDelta = new Vector2(64f, 64f);

        Image playerImg = CreateChild<Image>("PlayerArrow", mapViewport);
        playerImg.sprite = sprites.PlayerArrow;
        playerImg.color = new Color(1f, 1f, 1f, 1f);
        playerImg.raycastTarget = false;
        playerMarker = playerImg.rectTransform;
        playerMarker.anchorMin = playerMarker.anchorMax = new Vector2(0.5f, 0.5f);
        playerMarker.sizeDelta = new Vector2(20f, 20f);

        // 6. North compass badge at top edge (2x supersampled for razor-sharp rendering)
        Image northBg = CreateChild<Image>("CompassNorthBadge", mapViewport);
        northBg.sprite = sprites.CircleFill;
        northBg.color = new Color(0.05f, 0.11f, 0.18f, 0.92f);
        northBg.raycastTarget = false;
        RectTransform northRect = northBg.rectTransform;
        northRect.anchorMin = northRect.anchorMax = new Vector2(0.5f, 1f);
        northRect.pivot = new Vector2(0.5f, 1f);
        northRect.anchoredPosition = new Vector2(0f, -6f);
        northRect.sizeDelta = new Vector2(26f, 26f);

        Text northText = CreateChild<Text>("NLabel", northRect);
        northText.rectTransform.anchorMin = northText.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        northText.rectTransform.sizeDelta = new Vector2(52f, 52f);
        northText.rectTransform.localScale = new Vector3(0.5f, 0.5f, 1f);
        northText.font = PlayerGuiFont.Load();
        northText.text = "N";
        northText.fontSize = 28;
        northText.fontStyle = FontStyle.Bold;
        northText.alignment = TextAnchor.MiddleCenter;
        northText.horizontalOverflow = HorizontalWrapMode.Overflow;
        northText.verticalOverflow = VerticalWrapMode.Overflow;
        northText.color = new Color(0.45f, 0.94f, 1f, 1f);
        northText.raycastTarget = false;
    }

    private void Update()
    {
        if (doorInteraction != null && doorInteraction.IsBatteryInserted && !isHiddenAfterBattery)
        {
            OnBatteryInserted();
        }

        if (isHiddenAfterBattery)
        {
            if (hideRoot != null && hideRoot.activeSelf)
            {
                hideFadeAlpha = Mathf.MoveTowards(hideFadeAlpha, 0f, Time.unscaledDeltaTime * 2.4f);
                if (hideGroup != null) hideGroup.alpha = hideFadeAlpha;
                if (hideFadeAlpha <= 0.005f)
                {
                    hideRoot.SetActive(false);
                }
            }
            return;
        }

        UpdatePlayerMarker();
        UpdateActiveScanPing();
        UpdateLandmarks();
    }

    private void OnBatteryInserted()
    {
        isHiddenAfterBattery = true;
    }

    private void UpdatePlayerMarker()
    {
        if (playerTransform == null || playerMarker == null || mapViewport == null) return;

        Vector2 localPos = WorldToMapLocal(playerTransform.position, clampToBounds: true);
        if (float.IsNaN(lastPlayerMarkerPos.x) || (localPos - lastPlayerMarkerPos).sqrMagnitude > 0.01f)
        {
            lastPlayerMarkerPos = localPos;
            playerMarker.anchoredPosition = localPos;
            if (fovConeMarker != null) fovConeMarker.anchoredPosition = localPos;
        }

        Vector3 forward = playerTransform.forward;
        if (cachedMainCamera == null || !cachedMainCamera.enabled || !cachedMainCamera.gameObject.activeInHierarchy)
        {
            cachedMainCamera = Camera.main;
        }
        Camera cam = cachedMainCamera;
        if (cam != null && cam.enabled)
        {
            Vector3 camFwd = cam.transform.forward;
            camFwd.y = 0f;
            if (camFwd.sqrMagnitude > 0.0001f) forward = camFwd.normalized;
        }
        else
        {
            forward.y = 0f;
            if (forward.sqrMagnitude > 0.0001f) forward.Normalize();
        }

        // +Z is UP on the North-up minimap; +X is RIGHT -> clockwise rotation is negative Z in UI.
        float zAngle = -Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
        if (float.IsNaN(lastPlayerYawAngle) || Mathf.Abs(Mathf.DeltaAngle(lastPlayerYawAngle, zAngle)) > 0.1f)
        {
            lastPlayerYawAngle = zAngle;
            Quaternion rot = Quaternion.Euler(0f, 0f, zAngle);
            playerMarker.localRotation = rot;
            if (fovConeMarker != null) fovConeMarker.localRotation = rot;
        }
    }

    private void UpdateActiveScanPing()
    {
        if (pingRingImage == null || pingRingMarker == null || scanner == null || mapViewport == null) return;

        if (!scanner.IsRunning || scanner.ActiveScanWorldRadius <= 0.05f)
        {
            Color c = pingRingImage.color;
            if (c.a > 0f)
            {
                c.a = 0f;
                pingRingImage.color = c;
            }
            return;
        }

        float viewWidth = mapViewport.rect.width > 1f ? mapViewport.rect.width : 288f;
        float diameterPx = (scanner.ActiveScanWorldRadius * 2f / MapWorldSize) * viewWidth;
        pingRingMarker.anchoredPosition = WorldToMapLocal(scanner.ActiveScanOrigin, clampToBounds: false);
        pingRingMarker.sizeDelta = new Vector2(diameterPx, diameterPx);
        float alpha = (1f - scanner.ScanProgress01) * 0.72f;
        pingRingImage.color = new Color(0.32f, 0.92f, 1f, Mathf.Clamp01(alpha));
    }

    private void UpdateLandmarks()
    {
        if (doorInteraction == null) return;

        bool readyForBattery = detector != null && detector.IsAllSearchablesFound() && !doorInteraction.IsBatteryInserted;
        int readyState = readyForBattery ? 1 : 0;

        if (consoleMarkerImage != null && readyState != lastReadyForBatteryState)
        {
            lastReadyForBatteryState = readyState;
            consoleMarkerImage.color = readyForBattery
                ? new Color(1f, 0.84f, 0.25f, 1f)
                : new Color(0.68f, 0.82f, 0.94f, 0.80f);
        }

        if (consolePulseImage != null && consolePulseMarker != null)
        {
            if (readyForBattery)
            {
                float t = Mathf.Repeat(Time.unscaledTime * 1.15f, 1f);
                float size = Mathf.Lerp(14f, 44f, t);
                consolePulseMarker.sizeDelta = new Vector2(size, size);
                consolePulseImage.color = new Color(1f, 0.80f, 0.22f, (1f - t) * 0.85f);
            }
            else if (consolePulseImage.color.a > 0f)
            {
                consolePulseImage.color = new Color(1f, 0.80f, 0.22f, 0f);
            }
        }

        int openState = doorInteraction.IsOpen ? 1 : 0;
        if (gateMarkerImage != null && openState != lastDoorOpenState)
        {
            lastDoorOpenState = openState;
            gateMarkerImage.color = doorInteraction.IsOpen
                ? new Color(0.28f, 0.96f, 0.62f, 1f)
                : new Color(0.55f, 0.85f, 1f, 0.9f);
        }
    }

    private Vector2 WorldToMapUV(Vector3 worldPos)
    {
        float half = MapWorldSize * 0.5f;
        float minX = mapCenterXZ.x - half;
        float minZ = mapCenterXZ.y - half;
        float u = (worldPos.x - minX) / MapWorldSize;
        float v = (worldPos.z - minZ) / MapWorldSize;
        return new Vector2(u, v);
    }

    private Vector2 WorldToMapLocal(Vector3 worldPos, bool clampToBounds = true)
    {
        Vector2 uv = WorldToMapUV(worldPos);
        if (clampToBounds)
        {
            uv.x = Mathf.Clamp(uv.x, 0.04f, 0.96f);
            uv.y = Mathf.Clamp(uv.y, 0.04f, 0.96f);
        }
        float w = mapViewport != null && mapViewport.rect.width > 1f ? mapViewport.rect.width : 288f;
        float h = mapViewport != null && mapViewport.rect.height > 1f ? mapViewport.rect.height : 288f;
        return new Vector2((uv.x - 0.5f) * w, (uv.y - 0.5f) * h);
    }

    public void RedrawTrilaterationCircles()
    {
        if (circlesOverlayTex == null || circlePixels == null) return;

        ClearOverlayBuffer();

        if (detector != null && !detector.IsAllSearchablesFound())
        {
            IReadOnlyList<TreasureDetector.ScanRecord> records = detector.ScanRecords;
            for (int i = 0; i < records.Count; i++)
            {
                TreasureDetector.ScanRecord rec = records[i];
                Color ringColor = ScanRingColors[i % ScanRingColors.Length];
                Vector2 uv = WorldToMapUV(rec.Position);
                float cx = uv.x * MapResolution;
                float cy = uv.y * MapResolution;
                float radiusPx = (rec.Distance / MapWorldSize) * MapResolution;

                DrawAntiAliasedCircle(cx, cy, radiusPx, ringColor);
                DrawScanOriginPin(cx, cy, ringColor);
            }

            // Highlight intersections where 2 or 3 scan circles cross for crisp trilateration readability
            if (records.Count >= 2)
            {
                HighlightIntersections(records.Count);
            }
        }

        circlesOverlayTex.SetPixels32(circlePixels);
        circlesOverlayTex.Apply(false, false);
    }

    private void ClearOverlayBuffer()
    {
        System.Array.Clear(circlePixels, 0, circlePixels.Length);
        System.Array.Clear(circleOverlapCounts, 0, circleOverlapCounts.Length);
    }

    private void DrawAntiAliasedCircle(float cx, float cy, float radiusPx, Color color)
    {
        const float coreHalfWidth = 1.65f;
        const float glowHalfWidth = 4.6f;

        int minX = Mathf.Max(0, Mathf.FloorToInt(cx - radiusPx - glowHalfWidth - 2f));
        int maxX = Mathf.Min(MapResolution - 1, Mathf.CeilToInt(cx + radiusPx + glowHalfWidth + 2f));
        int minY = Mathf.Max(0, Mathf.FloorToInt(cy - radiusPx - glowHalfWidth - 2f));
        int maxY = Mathf.Min(MapResolution - 1, Mathf.CeilToInt(cy + radiusPx + glowHalfWidth + 2f));

        for (int y = minY; y <= maxY; y++)
        {
            float dy = (y + 0.5f) - cy;
            float dy2 = dy * dy;
            int row = y * MapResolution;

            for (int x = minX; x <= maxX; x++)
            {
                float dx = (x + 0.5f) - cx;
                float dist = Mathf.Sqrt(dx * dx + dy2);
                float delta = Mathf.Abs(dist - radiusPx);
                if (delta > glowHalfWidth) continue;

                float core = 1f - SmoothStep(coreHalfWidth * 0.45f, coreHalfWidth + 0.85f, delta);
                float glow = (1f - SmoothStep(coreHalfWidth * 0.5f, glowHalfWidth, delta)) * 0.36f;
                float alpha = Mathf.Clamp01(Mathf.Max(core, glow));

                if (alpha <= 0.005f) continue;

                int idx = row + x;
                if (delta <= coreHalfWidth + 1.2f && circleOverlapCounts[idx] < 255)
                {
                    circleOverlapCounts[idx]++;
                }

                // Brighten core center slightly for crisp vector-like clarity
                Color shaded = Color.Lerp(color, Color.white, core * 0.25f);
                BlendAdditiveAlpha(idx, shaded, alpha * 0.95f);
            }
        }
    }

    private void DrawScanOriginPin(float cx, float cy, Color color)
    {
        const float outerR = 6.5f;
        int minX = Mathf.Max(0, Mathf.FloorToInt(cx - outerR - 1f));
        int maxX = Mathf.Min(MapResolution - 1, Mathf.CeilToInt(cx + outerR + 1f));
        int minY = Mathf.Max(0, Mathf.FloorToInt(cy - outerR - 1f));
        int maxY = Mathf.Min(MapResolution - 1, Mathf.CeilToInt(cy + outerR + 1f));

        for (int y = minY; y <= maxY; y++)
        {
            float dy = (y + 0.5f) - cy;
            int row = y * MapResolution;
            for (int x = minX; x <= maxX; x++)
            {
                float dx = (x + 0.5f) - cx;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                if (r > outerR) continue;

                float centerDot = 1f - SmoothStep(2.0f, 3.2f, r);
                float pinRing = 1f - SmoothStep(0.6f, 1.5f, Mathf.Abs(r - 5.0f));
                float alpha = Mathf.Clamp01(Mathf.Max(centerDot, pinRing * 0.8f));
                if (alpha <= 0.01f) continue;

                Color pinCol = Color.Lerp(color, Color.white, centerDot * 0.45f);
                BlendAdditiveAlpha(row + x, pinCol, alpha);
            }
        }
    }

    private void HighlightIntersections(int scanCount)
    {
        byte threshold = (byte)(scanCount >= 3 ? 3 : 2);
        for (int i = 0; i < circleOverlapCounts.Length; i++)
        {
            if (circleOverlapCounts[i] >= threshold)
            {
                BlendAdditiveAlpha(i, new Color(1f, 0.98f, 0.85f, 1f), scanCount >= 3 ? 0.65f : 0.30f);
            }
        }
    }

    private void BlendAdditiveAlpha(int idx, Color src, float srcAlpha)
    {
        Color32 dst = circlePixels[idx];
        float da = dst.a / 255f;
        float outA = Mathf.Clamp01(srcAlpha + da * (1f - srcAlpha));
        if (outA <= 0.001f) return;

        float r = Mathf.Clamp01((src.r * srcAlpha + (dst.r / 255f) * da * (1f - srcAlpha * 0.35f)) / outA);
        float g = Mathf.Clamp01((src.g * srcAlpha + (dst.g / 255f) * da * (1f - srcAlpha * 0.35f)) / outA);
        float b = Mathf.Clamp01((src.b * srcAlpha + (dst.b / 255f) * da * (1f - srcAlpha * 0.35f)) / outA);

        circlePixels[idx] = new Color32(
            (byte)Mathf.RoundToInt(r * 255f),
            (byte)Mathf.RoundToInt(g * 255f),
            (byte)Mathf.RoundToInt(b * 255f),
            (byte)Mathf.RoundToInt(outA * 255f)
        );
    }

    /// <summary>
    /// Captures a single top-down orthographic view of Area 1 while hiding uncollected targets,
    /// the player mesh, and the scanball, then immediately destroys the temporary camera.
    /// </summary>
    private Texture2D CaptureArea1MapTexture()
    {
        List<Renderer> hiddenRenderers = new List<Renderer>();

        // Hide uncollected targets so their locations are never spoiled on the minimap
        if (detector != null && detector.targetBottles != null)
        {
            for (int i = 0; i < detector.targetBottles.Count; i++)
            {
                Transform t = detector.targetBottles[i];
                if (t == null) continue;
                HideRenderersOf(t, hiddenRenderers);
            }
        }

        // Hide player and scanball so they aren't baked into the static map background
        if (playerTransform != null) HideRenderersOf(playerTransform, hiddenRenderers);
        if (scanner != null) HideRenderersOf(scanner.transform, hiddenRenderers);

        Texture2D tex = new Texture2D(MapResolution, MapResolution, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };

        RenderTexture rt = RenderTexture.GetTemporary(MapResolution, MapResolution, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        GameObject camGo = new GameObject("Level01_MinimapCaptureCam_Temp");
        RenderTexture previousActive = RenderTexture.active;
        bool previousFog = RenderSettings.fog;

        try
        {
            RenderSettings.fog = false;
            Camera capCam = camGo.AddComponent<Camera>();
            capCam.transform.position = new Vector3(mapCenterXZ.x, 26f, mapCenterXZ.y);
            capCam.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            capCam.orthographic = true;
            capCam.orthographicSize = MapWorldSize * 0.5f;
            capCam.aspect = 1f;
            capCam.nearClipPlane = 0.5f;
            capCam.farClipPlane = 45f;
            capCam.clearFlags = CameraClearFlags.SolidColor;
            capCam.backgroundColor = new Color(0.05f, 0.09f, 0.14f, 1f);
            capCam.allowHDR = false;
            capCam.allowMSAA = false;
            capCam.targetTexture = rt;
            capCam.Render();

            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, MapResolution, MapResolution), 0, 0, false);
            tex.Apply(false, false);
        }
        finally
        {
            RenderSettings.fog = previousFog;
            RenderTexture.active = previousActive;
            RenderTexture.ReleaseTemporary(rt);
            DestroyImmediate(camGo);

            for (int i = 0; i < hiddenRenderers.Count; i++)
            {
                if (hiddenRenderers[i] != null) hiddenRenderers[i].enabled = true;
            }
        }

        StylizeCapturedMap(tex);
        return tex;
    }

    private static void HideRenderersOf(Transform root, List<Renderer> list)
    {
        Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] != null && renderers[i].enabled)
            {
                renderers[i].enabled = false;
                list.Add(renderers[i]);
            }
        }
    }

    private void StylizeCapturedMap(Texture2D tex)
    {
        Color32[] pixels = tex.GetPixels32();

        // Detect headless / nographics render where all pixels are identical
        bool isUniform = true;
        Color32 first = pixels[0];
        for (int i = 1; i < pixels.Length; i += 37)
        {
            if (Mathf.Abs(pixels[i].r - first.r) > 2 || Mathf.Abs(pixels[i].g - first.g) > 2 || Mathf.Abs(pixels[i].b - first.b) > 2)
            {
                isUniform = false;
                break;
            }
        }

        float half = MapWorldSize * 0.5f;
        float minX = mapCenterXZ.x - half;
        float minZ = mapCenterXZ.y - half;

        for (int y = 0; y < MapResolution; y++)
        {
            float worldZ = minZ + (y + 0.5f) / MapResolution * MapWorldSize;
            int row = y * MapResolution;

            for (int x = 0; x < MapResolution; x++)
            {
                float worldX = minX + (x + 0.5f) / MapResolution * MapWorldSize;
                int idx = row + x;

                bool insideArea1 = worldX >= 0f && worldX <= 25f && worldZ >= -25f && worldZ <= 0f;

                Color baseCol;
                if (isUniform)
                {
                    baseCol = insideArea1
                        ? new Color(0.11f, 0.19f, 0.27f, 1f)
                        : new Color(0.05f, 0.09f, 0.14f, 1f);
                }
                else
                {
                    Color32 raw = pixels[idx];
                    float r = raw.r / 255f;
                    float g = raw.g / 255f;
                    float b = raw.b / 255f;
                    float lum = r * 0.299f + g * 0.587f + b * 0.114f;

                    // Cool tactical radar grading so terrain features stay clear while bright rings pop
                    float desatR = Mathf.Lerp(lum, r, 0.32f);
                    float desatG = Mathf.Lerp(lum, g, 0.35f);
                    float desatB = Mathf.Lerp(lum, b, 0.42f);

                    baseCol = new Color(
                        0.05f + desatR * 0.36f,
                        0.10f + desatG * 0.44f,
                        0.16f + desatB * 0.52f,
                        1f
                    );

                    // Gently dim outside Area 1 boundary so Area 1 clearly stands out
                    if (!insideArea1)
                    {
                        baseCol *= 0.52f;
                        baseCol.a = 1f;
                    }
                }

                // Subtle 5m tactical coordinate grid
                float gx = Mathf.Abs(Mathf.Repeat(worldX + 2.5f, 5f) - 2.5f);
                float gz = Mathf.Abs(Mathf.Repeat(worldZ + 2.5f, 5f) - 2.5f);
                if (gx < 0.09f || gz < 0.09f)
                {
                    baseCol = Color.Lerp(baseCol, new Color(0.24f, 0.62f, 0.80f, 1f), insideArea1 ? 0.16f : 0.07f);
                }

                // Crisp Area 1 perimeter highlight along X=0, X=25, Z=-25, Z=0
                float borderDistX = Mathf.Min(Mathf.Abs(worldX - 0f), Mathf.Abs(worldX - 25f));
                float borderDistZ = Mathf.Min(Mathf.Abs(worldZ - (-25f)), Mathf.Abs(worldZ - 0f));
                bool onArea1Border = (borderDistX < 0.18f && worldZ >= -25.18f && worldZ <= 0.18f) ||
                                     (borderDistZ < 0.18f && worldX >= -0.18f && worldX <= 25.18f);
                if (onArea1Border)
                {
                    // Leave a small clear opening at ABDoor (X around 10.5..14.5, Z≈0)
                    bool isDoorGap = Mathf.Abs(worldZ) < 0.25f && worldX > 10.3f && worldX < 14.7f;
                    if (!isDoorGap)
                    {
                        baseCol = Color.Lerp(baseCol, new Color(0.32f, 0.84f, 1.0f, 1f), 0.52f);
                    }
                }

                pixels[idx] = (Color32)baseCol;
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply(false, false);
    }

    private static T CreateChild<T>(string name, Transform parent) where T : Component
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return go.AddComponent<T>();
    }

    private static void StretchFull(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private static float SmoothStep(float edge0, float edge1, float x)
    {
        float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
        return t * t * (3f - 2f * t);
    }

    private void OnDestroy()
    {
        if (detector != null)
        {
            detector.ScanRecordsChanged -= RedrawTrilaterationCircles;
            detector.ProgressChanged -= RedrawTrilaterationCircles;
        }
        if (doorInteraction != null)
        {
            doorInteraction.BatteryInserted -= OnBatteryInserted;
        }
        if (mapBackgroundTex != null) Destroy(mapBackgroundTex);
        if (circlesOverlayTex != null) Destroy(circlesOverlayTex);
    }
}
