// Every shader of the app. Matrices are row-major with row vectors, as System.Numerics has them.

cbuffer Frame : register(b0)
{
    row_major float4x4 VP;
    row_major float4x4 LVP;
    float3 Cam;      float Dim;          // Dim: 0 = the room as it is, 1 = blurred and darkened behind a grid or preview
    float3 LightDir; float WallTheme;    // 0 = the floor's picture goes on, 1 = dark, 2 = light, 3 = a picture of their own
    float2 Screen;   float2 Room;        // pixels; the floor's half width and half depth
    float3 Accent;   float WallH;
    float  Reach;    float Shade;        // how far up the walls the wallpaper goes; how strong the ambient occlusion is
};

cbuffer Object : register(b1)
{
    row_major float4x4 World;
    float4 Size;     // half width, half thickness, half depth, number of layers
    float4 Fx;       // hover, glow, faded, opacity
    float4 Edge;     // the sides' colour; w = 1 in the hand, above all shade: its own shadow is thrown from elsewhere
};

Texture2D Pic : register(t0);
Texture2D<float> Shadow : register(t1);
Texture2D Blurred : register(t2);
Texture2D Strip : register(t3);         // the walls' own picture

SamplerState Smooth : register(s0);      // anisotropic, clamp
SamplerState Edgeless : register(s1);    // linear, transparent border
SamplerState Point : register(s2);

// ---------- light ----------

static const float2 Disk[16] =
{
    float2(-0.942, -0.399), float2(0.946, -0.769), float2(-0.094, -0.929), float2(0.345, 0.294),
    float2(-0.916, 0.458), float2(-0.815, -0.879), float2(-0.383, 0.277), float2(0.975, 0.756),
    float2(0.443, -0.975), float2(0.537, -0.474), float2(-0.265, -0.418), float2(0.792, 0.191),
    float2(-0.242, 0.997), float2(-0.814, 0.914), float2(0.199, 0.786), float2(0.144, -0.141)
};

float Noise(float2 p) { return frac(52.9829189 * frac(dot(p, float2(0.06711056, 0.00583715)))); }

// Soft shadows that widen with the height of what casts them, so a lifted icon reads as lifted.
float Lit(float3 p, float3 n, float2 pixel)
{
    float4 l = mul(float4(p + n * 0.02, 1), LVP);
    float3 s = float3(l.x * 0.5 + 0.5, 0.5 - l.y * 0.5, l.z);
    if (any(s.xy < 0) || any(s.xy > 1)) return 1;

    float a = Noise(pixel) * 6.2831853, sn = sin(a), cs = cos(a);
    float2x2 spin = float2x2(cs, sn, -sn, cs);
    const float reach = 0.022;
    float depth = 0, hits = 0;
    [unroll] for (int i = 0; i < 16; i += 2)
    {
        float d = Shadow.SampleLevel(Point, s.xy + mul(Disk[i], spin) * reach, 0);
        if (d < s.z - 0.0008) { depth += d; hits++; }
    }
    if (hits == 0) return 1;
    float width = clamp((s.z - depth / hits) * 0.55, 0.0011, reach);
    float lit = 0;
    [unroll] for (int j = 0; j < 16; j++)
        lit += Shadow.SampleLevel(Point, s.xy + mul(Disk[j], spin) * width, 0) >= s.z - 0.0008 ? 1 : 0;
    return lit / 16;
}

// The same for the things: how much of a point's sky is taken by what lies around it. The shadow map says what stands
// where, seen from the light; every texel round the point is put back in the room and counts when it stands higher.
// By how much is left out on purpose: icons are thin, and their true occlusion is too faint to be seen.
float Near(float3 p, float3 n, float2 pixel)
{
    float4 l = mul(float4(p, 1), LVP);
    float3 s = float3(l.x * 0.5 + 0.5, 0.5 - l.y * 0.5, l.z);
    float3 x = float3(LVP._11, LVP._21, LVP._31), y = float3(LVP._12, LVP._22, LVP._32), z = float3(LVP._13, LVP._23, LVP._33);
    const float wide = 1.5;
    float reach = wide * length(x) * 0.5, taken = 0;
    x /= dot(x, x); y /= dot(y, y); z /= dot(z, z);
    if (any(s.xy < 0) || any(s.xy > 1)) return 1;
    const int points = 48;          // on a sunflower's spiral, evenly spread, turned a little from pixel to pixel
    float turn = Noise(pixel + 37) * 6.2831853;
    [loop] for (int i = 0; i < points; i++)
    {
        float2 o; sincos(turn + i * 2.3999632, o.y, o.x);
        o *= reach * sqrt((i + 0.5) / points);
        float3 q = 2 * o.x * x - 2 * o.y * y + (Shadow.SampleLevel(Point, s.xy + o, 0) - s.z) * z;
        float up = dot(q, n) - 0.02, far = dot(q, q);
        taken += saturate(up * 12) * saturate(1 - far / (wide * wide));
    }
    return 1 - saturate(taken / points * 2.3 * Shade);
}

// ---------- the room ----------

struct RoomV { float4 pos : SV_Position; float3 world : TEXCOORD0; nointerpolation float3 normal : TEXCOORD1; };

RoomV RoomVS(uint id : SV_VertexID)
{
    static const float2 quad[6] = { float2(-1, -1), float2(1, -1), float2(1, 1), float2(-1, -1), float2(1, 1), float2(-1, 1) };
    float2 q = quad[id % 6];
    uint face = id / 6;
    float up = (q.y * 0.5 + 0.5) * WallH;
    float near = Room.y + 5;        // floor and side walls go on under the taskbar and what is see-through down there
    RoomV o;
    if (face == 0)      { o.world = float3(q.x * Room.x, 0, q.y > 0 ? near : -Room.y); o.normal = float3(0, 1, 0); }
    else if (face == 1) { o.world = float3(q.x * Room.x, up, -Room.y);     o.normal = float3(0, 0, 1); }
    else if (face == 2) { o.world = float3(-Room.x, up, q.x > 0 ? near : -Room.y);     o.normal = float3(1, 0, 0); }
    else if (face == 3) { o.world = float3(Room.x, up, q.x > 0 ? near : -Room.y);      o.normal = float3(-1, 0, 0); }
    else                { o.world = float3(q.x * Room.x, up, Room.y);      o.normal = float3(0, 0, -1); }
    o.pos = mul(float4(o.world, 1), VP);
    return o;
}

// Ambient occlusion, worked out instead of sampled: the share of a point's sky that a wall standing at distance d takes.
// Drawn far stronger than it is in truth (there it is a half in the very corner), to be seen on any picture.
float Open(float d) { d = max(d, 0); return saturate(1 - 0.92 * Shade * (1 - d / sqrt(d * d + 30))); }

// The wallpaper as one sheet, on the floor and folded up the walls: every wall shows its part in its own perspective.
// A plane seen from a point is what keeps straight lines straight on each wall and lets two walls meet in the same
// point of the picture at their corner; the point is above the floor's near edge, so high that the picture is about
// as large on the walls as on the floor. What is above the sheet's edge (the screen's far corners) turns back.
float3 Sheet(float3 p)
{
    const float High = 25;
    float2 at = float2(p.x, p.z - Room.y) * High / max(High - p.y, 1);
    float wide = 2 * Room.x * High / max(High - Reach, 1), deep = wide * Screen.y / Screen.x;
    float2 uv = float2(at.x / wide + 0.5, at.y / deep + Room.y / Room.x * Screen.x / Screen.y);
    // a picture is cut to the screen's shape beforehand; a video is not, and fills it here
    float w, h; Pic.GetDimensions(w, h);
    float shape = w / h * Screen.y / Screen.x;
    uv = (uv - 0.5) * float2(min(1, 1 / shape), min(1, shape)) + 0.5;
    return Pic.Sample(Smooth, 1 - abs(1 - abs(uv))).rgb;
}

// The walls' own picture is one strip, left wall, back wall, right wall, as if they were unfolded, 12 high: a little
// more than is ever seen. It fills the strip and is centred on it.
float3 Panorama(float3 p, float3 n)
{
    const float High = 12;
    float round = 4 * Room.y + 2 * Room.x;
    float at = abs(n.z) > 0.5 ? 2 * Room.y + Room.x + p.x : n.x > 0 ? Room.y - p.z : round - Room.y + p.z;
    float w, h; Strip.GetDimensions(w, h);
    float wide = max(round, High * w / h);
    float2 uv = float2((at - round / 2) / wide, (High / 2 - p.y) / wide * w / h) + 0.5;
    return Strip.Sample(Smooth, 1 - abs(1 - abs(uv))).rgb;
}

// The room's own light on the paper, whatever is printed on it: on black this is what the corners' shade is seen in.
static const float3 Sheen = float3(0.0180, 0.0200, 0.0240);

float4 RoomPS(RoomV i) : SV_Target
{
    clip(dot(i.normal, Cam - i.world));       // a wall between the camera and the room is not there
    float3 p = i.world;
    float2 uv = p.xz / (Room * 2) + 0.5;
    float3 c;
    if (i.normal.y > 0.5)
    {
        c = Sheet(p);
        float open = Open(Room.x - abs(p.x)) * Open(p.z + Room.y) * Near(p, i.normal, i.pos.xy);
        c = (c + Sheen * 0.6) * open;
        float r = length(p.xz / Room);
        c *= 1.03 - 0.16 * smoothstep(0.5, 1.45, r);
        c *= lerp(0.40, 1, Lit(p, i.normal, i.pos.xy));
    }
    else if (WallTheme < 0.5 || WallTheme > 2.5)
    {
        float side = abs(i.normal.z) > 0.5 ? Room.x - abs(p.x) : p.z + Room.y;
        float open = Open(p.y) * Open(side) * Near(p, i.normal, i.pos.xy), face = abs(i.normal.x) > 0.5 ? 0.8 : 1;
        c = WallTheme < 0.5 ? Sheet(p) : Panorama(p, i.normal);
        c = (c + Sheen) * open * face * lerp(0.6, 1, Lit(p, i.normal, i.pos.xy));
    }
    else
    {
        // Plain walls, with a breath of the wallpaper going on from the floor's edge.
        float up = p.y;
        float2 m = abs(i.normal.z) > 0.5
            ? float2(uv.x, i.normal.z > 0 ? up / (Room.y * 2) : 1 - up / (Room.y * 2))
            : float2(i.normal.x > 0 ? up / (Room.x * 2) : 1 - up / (Room.x * 2), uv.y);
        float3 paper = Blurred.SampleLevel(Smooth, m, 0).rgb;
        c = WallTheme < 1.5 ? float3(0.022, 0.024, 0.03) + paper * 0.03 : float3(0.62, 0.63, 0.66) + paper * 0.08;
        float side = abs(i.normal.z) > 0.5 ? Room.x - abs(p.x) : p.z + Room.y;
        c *= Open(up) * Open(side) * Near(p, i.normal, i.pos.xy);
        c *= abs(i.normal.x) > 0.5 ? 0.82 : 1;
        c *= lerp(0.18, 1, exp(-up * 0.11));
        c *= lerp(0.6, 1, Lit(p, i.normal, i.pos.xy));
    }
    return float4(c, 1);
}

// ---------- things: icons cut out of a sheet, papers and photos as thin boxes ----------

struct ThingV
{
    float4 pos : SV_Position; float2 uv : TEXCOORD0; float3 world : TEXCOORD1;
    nointerpolation float3 normal : TEXCOORD2; nointerpolation float level : TEXCOORD3;
};

static const float2 Quad[6] = { float2(-1, -1), float2(1, -1), float2(1, 1), float2(-1, -1), float2(1, 1), float2(-1, 1) };

// An icon is its own picture stacked in thin layers, top first: a solid cut-out, whatever its shape.
ThingV CutVS(uint id : SV_VertexID, uint layer : SV_InstanceID)
{
    float2 q = Quad[id];
    ThingV o;
    o.level = 1 - layer / max(Size.w - 1, 1);
    float4 w = mul(float4(q.x * Size.x, lerp(-Size.y, Size.y, o.level), q.y * Size.z, 1), World);
    o.world = w.xyz;
    o.normal = mul(float4(0, 1, 0, 0), World).xyz;
    o.uv = q * 0.5 + 0.5;
    o.pos = mul(w, VP);
    return o;
}

ThingV BoxVS(uint id : SV_VertexID)
{
    float2 q = Quad[id % 6];
    uint face = id / 6;
    float3 n = face == 0 ? float3(0, 1, 0) : face == 1 ? float3(0, -1, 0) : face == 2 ? float3(1, 0, 0)
             : face == 3 ? float3(-1, 0, 0) : face == 4 ? float3(0, 0, 1) : float3(0, 0, -1);
    float3 l = face < 2 ? float3(q.x, n.y, q.y) : face < 4 ? float3(n.x, q.y, q.x) : float3(q.x, q.y, n.z);
    ThingV o;
    float4 w = mul(float4(l * Size.xyz, 1), World);
    o.world = w.xyz;
    o.normal = mul(float4(n, 0), World).xyz;
    o.uv = q * 0.5 + 0.5;
    o.level = face == 0 ? 1 : 0;
    o.pos = mul(w, VP);
    return o;
}

float3 Shaded(float3 c, ThingV i, float light)
{
    float3 v = normalize(Cam - i.world), h = normalize(v - LightDir);
    float d = saturate(dot(i.normal, -LightDir));
    c *= 0.62 + 0.46 * d * light;
    c += pow(saturate(dot(i.normal, h)), 60) * 0.06 * light;
    c += c * Fx.x * 0.16 + Accent * Fx.y * 0.07;
    float grey = dot(c, float3(0.3, 0.59, 0.11));
    return lerp(c, grey * 0.35, Fx.z * 0.8);
}

float4 CutPS(ThingV i) : SV_Target
{
    float4 t = Pic.Sample(Smooth, i.uv);
    float a = saturate((t.a - 0.5) / max(fwidth(t.a), 0.0001) + 0.5);
    clip(a - 0.02);
    float3 c = t.rgb;
    if (i.level > 0.999)
    {
        // The rim catches the light, as a bevel would: the slope of the picture's own outline.
        float w, hh; Pic.GetDimensions(w, hh);
        float2 px = 2.5 / float2(w, hh);
        float2 slope = float2(Pic.SampleLevel(Edgeless, i.uv + float2(px.x, 0), 2).a - Pic.SampleLevel(Edgeless, i.uv - float2(px.x, 0), 2).a,
                              Pic.SampleLevel(Edgeless, i.uv + float2(0, px.y), 2).a - Pic.SampleLevel(Edgeless, i.uv - float2(0, px.y), 2).a);
        c += dot(slope, float2(0.5, 0.8)) * 0.16;
        c = Shaded(max(c, 0), i, lerp(Lit(i.world, i.normal, i.pos.xy), 1, Edge.w)) * lerp(Near(i.world, i.normal, i.pos.xy), 1, Edge.w);
    }
    else c = Shaded(c * (0.30 + 0.30 * i.level), i, 0.7);
    return float4(c, a * Fx.w);
}

float4 BoxPS(ThingV i) : SV_Target
{
    float3 c = i.level > 0.5 ? Pic.Sample(Smooth, i.uv).rgb : Edge.rgb;
    float facing = i.level > 0.5 ? 1 : 0.55 + 0.4 * saturate(i.normal.z + 0.2);
    c = Shaded(c * facing, i, i.level > 0.5 ? lerp(Lit(i.world, i.normal, i.pos.xy), 1, Edge.w) : 0.6);
    return float4(i.level > 0.5 ? c * lerp(Near(i.world, i.normal, i.pos.xy), 1, Edge.w) : c, Fx.w);
}

// ---------- shadow map ----------

struct ShadowV { float4 pos : SV_Position; float2 uv : TEXCOORD0; };

ShadowV ShadowVS(uint id : SV_VertexID, uint layer : SV_InstanceID)
{
    float2 q = Quad[id];
    ShadowV o;
    o.pos = mul(mul(float4(q.x * Size.x, layer ? -Size.y : Size.y, q.y * Size.z, 1), World), LVP);
    o.uv = q * 0.5 + 0.5;
    return o;
}

void ShadowPS(ShadowV i) { clip(Pic.SampleLevel(Edgeless, i.uv, 1).a - 0.5); }

// ---------- glow around what is selected ----------

struct FlatV { float4 pos : SV_Position; float2 uv : TEXCOORD0; };

FlatV GlowVS(uint id : SV_VertexID)
{
    float2 q = Quad[id];
    float2 grow = 1 + 0.34 / max(Size.xz, 0.05);
    FlatV o;
    o.pos = mul(mul(float4(q.x * Size.x * grow.x, -Size.y * 0.9, q.y * Size.z * grow.y, 1), World), VP);
    o.uv = q * grow * 0.5 + 0.5;
    return o;
}

// The picture's outline, blurred: by a share of its size, read from its copy so many pixels large.
float Outline(float2 uv, float wide, float pixels)
{
    float w, h; Pic.GetDimensions(w, h);
    float2 px = wide * float2(1, w / h);
    float a = 0;
    [unroll] for (int k = 0; k < 16; k++) a += Pic.SampleLevel(Edgeless, uv + Disk[k] * px, log2(max(w, h) / pixels)).a;
    return a / 16;
}

// The place where a thing in the hand will land: its shadow there, plain to see on any picture.
float4 DropPS(FlatV i) : SV_Target { return float4(0, 0, 0, Outline(i.uv, 0.045, 40) * Edge.w * 0.55); }

float4 GlowPS(FlatV i) : SV_Target
{
    float a = saturate(Outline(i.uv, 0.05, 20) * 1.7);
    return float4(Accent * 1.5, a * Fx.y * 0.95);
}

// ---------- labels: a picture placed on the screen, at the depth of its thing ----------

FlatV LabelVS(uint id : SV_VertexID)
{
    float2 q = Quad[id] * 0.5 + 0.5;
    float2 p = Size.xy + q * Size.zw;
    FlatV o;
    o.pos = float4(p.x / Screen.x * 2 - 1, 1 - p.y / Screen.y * 2, Edge.x, 1);
    o.uv = q;
    return o;
}

float4 LabelPS(FlatV i) : SV_Target { return Pic.SampleLevel(Smooth, i.uv, 0) * Fx.w; }     // premultiplied

// ---------- the finished picture ----------

FlatV FullVS(uint id : SV_VertexID)
{
    FlatV o;
    o.uv = float2((id << 1) & 2, id & 2);
    o.pos = float4(o.uv * float2(2, -2) + float2(-1, 1), 0, 1);
    return o;
}

float4 BehindPS(FlatV i) : SV_Target
{
    float3 sharp = Pic.SampleLevel(Smooth, i.uv, 0).rgb, soft = 0;
    float level = 5 * Dim;
    float2 px = exp2(level) / Screen * 1.6;
    [unroll] for (int k = 0; k < 16; k++) soft += Pic.SampleLevel(Smooth, i.uv + Disk[k] * px, level).rgb;
    return float4(lerp(sharp, soft / 16, saturate(Dim * 4)) * lerp(1, 0.34, Dim), 1);
}

float4 FinalPS(FlatV i) : SV_Target
{
    float3 c = Pic.SampleLevel(Point, i.uv, 0).rgb;
    c = c <= 0.0031308 ? c * 12.92 : 1.055 * pow(abs(c), 1 / 2.4) - 0.055;
    return float4(c + (Noise(i.pos.xy) - 0.5) / 255, 1);         // dithered: the walls' long gradients showed bands
}
