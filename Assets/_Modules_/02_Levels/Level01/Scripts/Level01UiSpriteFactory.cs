using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Runtime procedural sprite generator strictly for Level01 visual HUD and minimap.
/// Produces anti-aliased 9-sliced rounded panels, borders, radial rings, and clean icons
/// with zero external asset or cross-level dependencies.
/// </summary>
public sealed class Level01UiSpriteFactory
{
    private readonly List<Texture2D> textures = new List<Texture2D>();
    private readonly List<Sprite> sprites = new List<Sprite>();

    public Sprite RoundedPanel { get; private set; }
    public Sprite RoundedBorder { get; private set; }
    public Sprite PillPanel { get; private set; }
    public Sprite CircleFill { get; private set; }
    public Sprite RadialRing { get; private set; }
    public Sprite PlayerArrow { get; private set; }
    public Sprite FovCone { get; private set; }
    public Sprite SonarIcon { get; private set; }
    public Sprite RecycleIcon { get; private set; }
    public Sprite BatteryIcon { get; private set; }
    public Sprite GateIcon { get; private set; }

    public Level01UiSpriteFactory()
    {
        RoundedPanel = BuildRoundedRect(64, 14f, 0f, false);
        RoundedBorder = BuildRoundedRect(64, 14f, 2.2f, true);
        PillPanel = BuildRoundedRect(64, 28f, 0f, false);
        CircleFill = BuildCircle(64);
        RadialRing = BuildRing(128, 0.76f, 0.96f);
        PlayerArrow = BuildPlayerArrow(64);
        FovCone = BuildFovCone(128, 34f);
        SonarIcon = BuildSonarIcon(64);
        RecycleIcon = BuildRecycleIcon(64);
        BatteryIcon = BuildBatteryIcon(64);
        GateIcon = BuildGateIcon(64);
    }

    public void Dispose()
    {
        for (int i = 0; i < sprites.Count; i++)
        {
            if (sprites[i] != null) Object.Destroy(sprites[i]);
        }
        sprites.Clear();

        for (int i = 0; i < textures.Count; i++)
        {
            if (textures[i] != null) Object.Destroy(textures[i]);
        }
        textures.Clear();
    }

    private Sprite Register(Texture2D tex, Vector4 border)
    {
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;
        tex.Apply(false, false);
        textures.Add(tex);
        Sprite sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border);
        sprites.Add(sprite);
        return sprite;
    }

    private static float SdRoundedBox(Vector2 p, Vector2 halfSize, float radius)
    {
        Vector2 q = new Vector2(Mathf.Abs(p.x), Mathf.Abs(p.y)) - halfSize + new Vector2(radius, radius);
        return Mathf.Min(Mathf.Max(q.x, q.y), 0f) + Vector2.Max(q, Vector2.zero).magnitude - radius;
    }

    private Sprite BuildRoundedRect(int size, float radius, float borderThickness, bool outlineOnly)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        Color32[] pixels = new Color32[size * size];
        float half = size * 0.5f;
        Vector2 halfSize = new Vector2(half - 1.5f, half - 1.5f);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                Vector2 p = new Vector2(x + 0.5f - half, y + 0.5f - half);
                float d = SdRoundedBox(p, halfSize, radius);
                float alpha;
                if (outlineOnly)
                {
                    float outer = 1f - SmoothStep(-0.75f, 0.75f, d);
                    float inner = 1f - SmoothStep(-0.75f, 0.75f, d + borderThickness);
                    alpha = Mathf.Clamp01(outer - inner);
                }
                else
                {
                    alpha = 1f - SmoothStep(-0.75f, 0.75f, d);
                }
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
            }
        }
        tex.SetPixels32(pixels);
        float slice = Mathf.Min(size * 0.45f, radius + 4f);
        return Register(tex, new Vector4(slice, slice, slice, slice));
    }

    private Sprite BuildCircle(int size)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        Color32[] pixels = new Color32[size * size];
        float half = size * 0.5f;
        float r = half - 1.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = x + 0.5f - half;
                float dy = y + 0.5f - half;
                float d = Mathf.Sqrt(dx * dx + dy * dy) - r;
                float alpha = 1f - SmoothStep(-0.85f, 0.85f, d);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
            }
        }
        tex.SetPixels32(pixels);
        return Register(tex, Vector4.zero);
    }

    private Sprite BuildRing(int size, float innerRatio, float outerRatio)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        Color32[] pixels = new Color32[size * size];
        float half = size * 0.5f;
        float rInner = half * innerRatio;
        float rOuter = half * outerRatio;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = x + 0.5f - half;
                float dy = y + 0.5f - half;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                float outer = 1f - SmoothStep(rOuter - 1.1f, rOuter + 1.1f, dist);
                float inner = SmoothStep(rInner - 1.1f, rInner + 1.1f, dist);
                float alpha = Mathf.Clamp01(outer * inner);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
            }
        }
        tex.SetPixels32(pixels);
        return Register(tex, Vector4.zero);
    }

    private Sprite BuildPlayerArrow(int size)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        Color32[] pixels = new Color32[size * size];
        float half = size * 0.5f;

        // Sharp navigation chevron pointing +Y (up) with subtle dark border for crisp readability
        Vector2 tip = new Vector2(0f, 0.78f);
        Vector2 leftWing = new Vector2(-0.56f, -0.58f);
        Vector2 rightWing = new Vector2(0.56f, -0.58f);
        Vector2 notch = new Vector2(0f, -0.22f);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                Vector2 p = new Vector2((x + 0.5f - half) / half, (y + 0.5f - half) / half);
                float dLeft = SdTriangle(p, tip, leftWing, notch);
                float dRight = SdTriangle(p, tip, notch, rightWing);
                float d = Mathf.Min(dLeft, dRight);

                float fill = 1f - SmoothStep(-0.04f, 0.04f, d);
                float border = 1f - SmoothStep(0.04f, 0.14f, d);
                float totalAlpha = Mathf.Clamp01(Mathf.Max(fill, border * 0.85f));
                Color c = Color.Lerp(new Color(0.03f, 0.10f, 0.18f, totalAlpha), new Color(1f, 1f, 1f, totalAlpha), fill);
                pixels[y * size + x] = (Color32)c;
            }
        }
        tex.SetPixels32(pixels);
        return Register(tex, Vector4.zero);
    }

    private Sprite BuildFovCone(int size, float halfAngleDeg)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        Color32[] pixels = new Color32[size * size];
        float half = size * 0.5f;
        float cosLimit = Mathf.Cos(halfAngleDeg * Mathf.Deg2Rad);
        float cosSoft = Mathf.Cos((halfAngleDeg + 7f) * Mathf.Deg2Rad);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                Vector2 p = new Vector2((x + 0.5f - half) / half, (y + 0.5f - half) / half);
                float r = p.magnitude;
                if (r < 0.02f || r > 1f)
                {
                    pixels[y * size + x] = new Color32(255, 255, 255, 0);
                    continue;
                }
                float cosAngle = p.y / r; // +Y is forward
                float angleMask = SmoothStep(cosSoft, cosLimit, cosAngle);
                float radialMask = (1f - SmoothStep(0.18f, 0.98f, r)) * SmoothStep(0.02f, 0.12f, r);
                float alpha = Mathf.Clamp01(angleMask * radialMask);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
            }
        }
        tex.SetPixels32(pixels);
        return Register(tex, Vector4.zero);
    }

    private Sprite BuildSonarIcon(int size)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        Color32[] pixels = new Color32[size * size];
        float half = size * 0.5f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                Vector2 p = new Vector2((x + 0.5f - half) / half, (y + 0.5f - half) / half);
                float r = p.magnitude;
                float dot = 1f - SmoothStep(0.14f, 0.21f, r);
                float ring1 = 1f - SmoothStep(0.045f, 0.085f, Mathf.Abs(r - 0.44f));
                float ring2 = 1f - SmoothStep(0.045f, 0.085f, Mathf.Abs(r - 0.76f));

                // Open gaps along diagonals so it reads cleanly as a radar/sonar pulse icon
                float angle = Mathf.Atan2(p.y, p.x);
                float arcMask = SmoothStep(-0.15f, 0.2f, Mathf.Cos(angle * 2f));
                float alpha = Mathf.Clamp01(Mathf.Max(dot, Mathf.Max(ring1, ring2 * 0.85f) * Mathf.Lerp(0.45f, 1f, arcMask)));
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
            }
        }
        tex.SetPixels32(pixels);
        return Register(tex, Vector4.zero);
    }

    private Sprite BuildRecycleIcon(int size)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        Color32[] pixels = new Color32[size * size];
        float half = size * 0.5f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                Vector2 p = new Vector2((x + 0.5f - half) / half, (y + 0.5f - half) / half);
                // Clean hexagonal beacon + inner diamond
                Vector2 ap = new Vector2(Mathf.Abs(p.x), Mathf.Abs(p.y));
                float hex = Mathf.Max(ap.x * 0.866025f + ap.y * 0.5f, ap.y) - 0.72f;
                float outerRing = (1f - SmoothStep(-0.04f, 0.04f, hex)) * SmoothStep(-0.20f, -0.12f, hex);
                float diamond = 1f - SmoothStep(-0.04f, 0.04f, (ap.x + ap.y) - 0.36f);
                float alpha = Mathf.Clamp01(Mathf.Max(outerRing, diamond));
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
            }
        }
        tex.SetPixels32(pixels);
        return Register(tex, Vector4.zero);
    }

    private Sprite BuildBatteryIcon(int size)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        Color32[] pixels = new Color32[size * size];
        float half = size * 0.5f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                Vector2 p = new Vector2((x + 0.5f - half) / half, (y + 0.5f - half) / half);
                // Battery body + top terminal + glowing inner charge bars
                float bodyOuter = SdRoundedBox(p + new Vector2(0f, 0.08f), new Vector2(0.46f, 0.64f), 0.10f);
                float bodyInner = SdRoundedBox(p + new Vector2(0f, 0.08f), new Vector2(0.32f, 0.50f), 0.04f);
                float shell = (1f - SmoothStep(-0.04f, 0.04f, bodyOuter)) * SmoothStep(-0.04f, 0.04f, bodyInner);
                float cap = 1f - SmoothStep(-0.04f, 0.04f, SdRoundedBox(p - new Vector2(0f, 0.70f), new Vector2(0.20f, 0.12f), 0.05f));
                float fill = 1f - SmoothStep(-0.04f, 0.04f, SdRoundedBox(p + new Vector2(0f, 0.14f), new Vector2(0.22f, 0.34f), 0.03f));
                float alpha = Mathf.Clamp01(Mathf.Max(Mathf.Max(shell, cap), fill * 0.9f));
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
            }
        }
        tex.SetPixels32(pixels);
        return Register(tex, Vector4.zero);
    }

    private Sprite BuildGateIcon(int size)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        Color32[] pixels = new Color32[size * size];
        float half = size * 0.5f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                Vector2 p = new Vector2((x + 0.5f - half) / half, (y + 0.5f - half) / half);
                float bar = 1f - SmoothStep(-0.04f, 0.04f, SdRoundedBox(p, new Vector2(0.76f, 0.24f), 0.08f));
                float leftPillar = 1f - SmoothStep(-0.04f, 0.04f, SdRoundedBox(p - new Vector2(-0.68f, 0f), new Vector2(0.16f, 0.44f), 0.05f));
                float rightPillar = 1f - SmoothStep(-0.04f, 0.04f, SdRoundedBox(p - new Vector2(0.68f, 0f), new Vector2(0.16f, 0.44f), 0.05f));
                float alpha = Mathf.Clamp01(Mathf.Max(bar, Mathf.Max(leftPillar, rightPillar)));
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
            }
        }
        tex.SetPixels32(pixels);
        return Register(tex, Vector4.zero);
    }

    private static float SdTriangle(Vector2 p, Vector2 p0, Vector2 p1, Vector2 p2)
    {
        Vector2 e0 = p1 - p0, e1 = p2 - p1, e2 = p0 - p2;
        Vector2 v0 = p - p0, v1 = p - p1, v2 = p - p2;
        Vector2 pq0 = v0 - e0 * Mathf.Clamp01(Vector2.Dot(v0, e0) / Vector2.Dot(e0, e0));
        Vector2 pq1 = v1 - e1 * Mathf.Clamp01(Vector2.Dot(v1, e1) / Vector2.Dot(e1, e1));
        Vector2 pq2 = v2 - e2 * Mathf.Clamp01(Vector2.Dot(v2, e2) / Vector2.Dot(e2, e2));
        float s = Mathf.Sign(e0.x * e2.y - e0.y * e2.x);
        Vector2 d = Vector2.Min(
            Vector2.Min(
                new Vector2(Vector2.Dot(pq0, pq0), s * (v0.x * e0.y - v0.y * e0.x)),
                new Vector2(Vector2.Dot(pq1, pq1), s * (v1.x * e1.y - v1.y * e1.x))),
            new Vector2(Vector2.Dot(pq2, pq2), s * (v2.x * e2.y - v2.y * e2.x)));
        return -Mathf.Sqrt(d.x) * Mathf.Sign(d.y);
    }

    private static float SmoothStep(float edge0, float edge1, float x)
    {
        float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
        return t * t * (3f - 2f * t);
    }
}
