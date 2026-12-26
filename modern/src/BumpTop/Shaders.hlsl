// Every shader of the app. Matrices are row-major with row vectors, as System.Numerics has them.

cbuffer Frame : register(b0)
{
    row_major float4x4 VP;
    row_major float4x4 LVP;
    float3 Cam;      float Dim;          // Dim: 0 = the room as it is, 1 = blurred and darkened behind a grid or preview
    float3 LightDir; float WallTheme;    // 0 = the wallpaper's colours, 1 = dark, 2 = light
    float2 Screen;   float2 Room;        // pixels; the floor's half width and half depth
    float3 Accent;   float WallH;
    float  Reach;                        // how far up the walls the wallpaper goes
};

cbuffer Object : register(b1)
{
    row_major float4x4 World;
    float4 Size;     // half width, half thickness, half depth, number of layers
    float4 Fx;       // hover, glow, faded, opacity
    float4 Edge;     // the sides' colour; w = 1 when the picture's own colours are used for them
};

Texture2D Pic : register(t0);
Texture2D<float> Shadow : register(t1);
Texture2D Blurred : register(t2);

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
// The walls count as 4 high, for higher up they give back what they take. In the very corner it is half in truth;
// a little more is taken here, so the edges are read on a dark or busy picture too.
float Open(float d) { d = max(d, 0); return lerp(0.34, 1, d / sqrt(d * d + 16)); }

// Light also bounces between the sides, more of it the lighter they are: a corner takes the picture's colour, not grey
// (the fit of Jimenez et al., "Practical Realtime Strategies for Accurate Indirect Occlusion").
float3 Bounced(float open, float3 paint)
{
    float3 a = 2.0404 * paint - 0.3324, b = -4.7951 * paint + 0.6417, c = 2.7552 * paint + 0.6903;
    return max(open, ((open * a + b) * open + c) * open);
}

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
    return Pic.Sample(Smooth, 1 - abs(1 - abs(uv))).rgb;
}

// The room's own light on the paper, whatever is printed on it: on black this is what the corners' shade is seen in.
static const float3 Sheen = float3(0.0125, 0.0140, 0.0170);

float4 RoomPS(RoomV i) : SV_Target
{
    clip(dot(i.normal, Cam - i.world));       // a wall between the camera and the room is not there
    float3 p = i.world;
    float2 uv = p.xz / (Room * 2) + 0.5;
    float3 c;
    if (i.normal.y > 0.5)
    {
        c = WallTheme < 0.5 ? Sheet(p) : Pic.Sample(Smooth, uv).rgb;
        float open = Open(Room.x - abs(p.x)) * Open(p.z + Room.y);
        c = c * Bounced(open, c) + (WallTheme < 0.5 ? Sheen * 0.55 * open * open : 0);
        float r = length(p.xz / Room);
        c *= 1.03 - 0.16 * smoothstep(0.5, 1.45, r);
        c *= lerp(0.40, 1, Lit(p, i.normal, i.pos.xy));
    }
    else if (WallTheme < 0.5)
    {
        // The picture goes on across the corners.
        float side = abs(i.normal.z) > 0.5 ? Room.x - abs(p.x) : p.z + Room.y;
        float open = Open(p.y) * Open(side), face = abs(i.normal.x) > 0.5 ? 0.8 : 1;
        c = Sheet(p);
        c = (c * Bounced(open, c) + Sheen * open * open) * face * lerp(0.6, 1, Lit(p, i.normal, i.pos.xy));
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
        c *= Bounced(Open(up) * Open(side), c);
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

float3 Shade(float3 c, ThingV i, float light)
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
        c = Shade(max(c, 0), i, Lit(i.world, i.normal, i.pos.xy));
    }
    else c = Shade(c * (0.30 + 0.30 * i.level), i, 0.7);
    return float4(c, a * Fx.w);
}

float4 BoxPS(ThingV i) : SV_Target
{
    float3 c = i.level > 0.5 ? Pic.Sample(Smooth, i.uv).rgb : Edge.rgb;
    float facing = i.level > 0.5 ? 1 : 0.55 + 0.4 * saturate(i.normal.z + 0.2);
    return float4(Shade(c * facing, i, i.level > 0.5 ? Lit(i.world, i.normal, i.pos.xy) : 0.6), Fx.w);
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

float4 GlowPS(FlatV i) : SV_Target
{
    float w, h; Pic.GetDimensions(w, h);
    float level = log2(max(w, h) / 20);
    float2 px = 0.05 * float2(1, w / h);
    float a = 0;
    [unroll] for (int k = 0; k < 16; k++) a += Pic.SampleLevel(Edgeless, i.uv + Disk[k] * px, level).a;
    a = saturate(a / 16 * 1.7);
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
