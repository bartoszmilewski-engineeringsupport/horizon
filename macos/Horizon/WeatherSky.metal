#include <metal_stdlib>
#include <SwiftUI/SwiftUI_Metal.h>
using namespace metal;

// The sky inside the dome, procedurally: domain-warped fractal noise for the
// clouds, lit from the sun's side so they have bright tops and shaded bellies,
// plus rain, snow, fog, lightning and stars. Everything is a function of the
// pixel and the clock, so there is no particle state to keep, and parameters
// that blend smoothly between conditions give smooth cross-fades.

// ---- noise -----------------------------------------------------------------

static float2 hash2(float2 p) {
    p = float2(dot(p, float2(127.1, 311.7)), dot(p, float2(269.5, 183.3)));
    return -1.0 + 2.0 * fract(sin(p) * 43758.5453123);
}

static float hash1(float2 p) {
    return fract(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453);
}

// Gradient noise, roughly -1..1.
static float gnoise(float2 p) {
    float2 i = floor(p);
    float2 f = fract(p);
    float2 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
    float a = dot(hash2(i + float2(0, 0)), f - float2(0, 0));
    float b = dot(hash2(i + float2(1, 0)), f - float2(1, 0));
    float c = dot(hash2(i + float2(0, 1)), f - float2(0, 1));
    float d = dot(hash2(i + float2(1, 1)), f - float2(1, 1));
    return mix(mix(a, b, u.x), mix(c, d, u.x), u.y);
}

// Fractal noise, 0..1.
static float fbm(float2 p, int octaves) {
    const float2x2 turn = float2x2(1.6, 1.2, -1.2, 1.6);
    float sum = 0.0, amp = 0.5;
    for (int i = 0; i < octaves; i++) {
        sum += amp * gnoise(p);
        p = turn * p;
        amp *= 0.5;
    }
    return clamp(sum * 0.9 + 0.5, 0.0, 1.0);
}

// Billowing cloud field: fractal noise warped by fractal noise.
static float cloudField(float2 p, float t) {
    // Gentle warp: enough to billow, not so much that it turns to marble.
    float2 warp = float2(fbm(p * 0.6 + float2(0.0, t * 0.02), 3),
                         fbm(p * 0.6 + float2(5.2, 1.3 - t * 0.015), 3));
    // Low octaves carry the shape; the high ones are kept faint for texture.
    return fbm(p + 0.7 * warp + float2(t * 0.04, 0.0), 5);
}

// ---- clouds ----------------------------------------------------------------

struct CloudSample {
    float density;
    float3 color;
};

static CloudSample cloudLayer(float2 uv, float t, float scale, float speed, float coverage,
                              float darkness, float night, float flash, float2 offset) {
    float2 p = uv * scale + offset + float2(t * speed, 0.0);
    float field = cloudField(p, t);

    // Coverage moves the threshold: 0 is a clear sky, 1 a closed lid.
    float edge = mix(0.92, 0.30, coverage);
    float density = smoothstep(edge, edge + 0.28, field);

    // Self-shadowing: a step toward the sun (upper left) into thinner cloud
    // means this point faces the light.
    float2 toSun = normalize(float2(-0.55, -0.85)) * 0.18;
    float towardSun = cloudField(p + toSun, t);
    float lit = clamp(0.62 + (field - towardSun) * 2.6, 0.0, 1.0);

    // Bellies darken toward the bottom of each cloud and of the sky.
    float belly = mix(1.0, 0.72, smoothstep(0.15, 1.0, uv.y));
    // Thick cores of heavy cloud swallow the light.
    float core = mix(1.0, 0.55, darkness * smoothstep(0.4, 1.0, density));

    float3 dayLight = float3(1.0, 0.985, 0.96);
    float3 nightLight = float3(0.55, 0.60, 0.72);
    float3 light = mix(dayLight, nightLight, night);
    float3 shade = mix(float3(0.74, 0.77, 0.83), float3(0.36, 0.39, 0.46), darkness);
    shade = mix(shade, float3(0.16, 0.18, 0.24), night);

    float3 color = mix(shade, light, lit * belly) * core;
    // Silver lining where thin cloud faces the sun.
    color += (1.0 - density) * lit * 0.25 * (1.0 - night) * (1.0 - darkness);
    // Lightning lights the clouds from inside.
    color += flash * float3(0.75, 0.78, 0.95) * (0.4 + 0.6 * density);

    CloudSample sample;
    sample.density = density;
    sample.color = color;
    return sample;
}

// ---- precipitation -------------------------------------------------------

static float rainLayer(float2 uv, float t, float columns, float rows, float speed, float seed) {
    float2 p = uv;
    p.x += p.y * 0.18;                       // wind slant
    float2 g = float2(p.x * columns, p.y * rows - t * speed);
    float2 id = floor(g);
    float2 f = fract(g);
    float present = step(0.45, hash1(id + seed));
    float x = 0.5 + (hash1(id + seed + 7.1) - 0.5) * 0.7;
    float start = hash1(id + seed + 3.7) * 0.5;
    float width = 0.06;
    float across = smoothstep(width, 0.0, abs(f.x - x));
    float along = smoothstep(start, start + 0.15, f.y) * smoothstep(start + 0.55, start + 0.3, f.y);
    return across * along * present;
}

static float snowLayer(float2 uv, float t, float cells, float speed, float size, float seed) {
    float2 p = uv * cells;
    p.y -= t * speed;
    p.x += sin(p.y * 0.9 + t * 0.7 + seed) * 0.35;
    float2 id = floor(p);
    float2 f = fract(p);
    float2 center = 0.2 + 0.6 * float2(hash1(id + seed), hash1(id + seed + 4.3));
    float present = step(0.35, hash1(id + seed + 9.1));
    float d = length(f - center);
    return smoothstep(size, size * 0.25, d) * present;
}

// ---- lightning -------------------------------------------------------------

static float lightningFlash(float t, thread float &cycleOut, thread float &localOut) {
    float period = 3.4;
    float cycle = floor(t / period);
    float local = t - cycle * period;
    cycleOut = cycle;
    localOut = local;
    if (hash1(float2(cycle, 1.7)) > 0.8) return 0.0;      // some periods stay dark
    float first = exp(-local * 16.0);
    float second = local > 0.17 ? 0.7 * exp(-(local - 0.17) * 18.0) : 0.0;
    return clamp(first + second, 0.0, 1.0);
}

static float bolt(float2 uv, float cycle, float flash) {
    if (flash < 0.05) return 0.0;
    float x0 = 0.3 + 0.4 * hash1(float2(cycle, 3.1));
    float bottom = 0.55 + 0.35 * hash1(float2(cycle, 8.4));
    float wander = (fbm(float2(uv.y * 5.0, cycle * 1.7), 4) - 0.5) * 0.35
                 + (fbm(float2(uv.y * 18.0, cycle * 3.3), 3) - 0.5) * 0.06;
    float d = abs(uv.x - (x0 + wander));
    float body = smoothstep(0.012, 0.0, d) + exp(-d * 45.0) * 0.35;
    float fade = smoothstep(bottom, bottom - 0.12, uv.y) * smoothstep(-0.05, 0.08, uv.y);
    return body * fade * flash;
}

// ---- stars ---------------------------------------------------------------

static float starField(float2 uv, float t) {
    float2 p = uv * 26.0;
    float2 id = floor(p);
    float2 f = fract(p);
    float pick = hash1(id);
    if (pick < 0.9) return 0.0;
    float2 c = 0.2 + 0.6 * float2(hash1(id + 2.3), hash1(id + 5.9));
    float twinkle = 0.55 + 0.45 * sin(t * (1.0 + 2.0 * hash1(id + 1.1)) + pick * 40.0);
    float size = 0.06 + 0.08 * hash1(id + 8.8);
    return smoothstep(size, 0.0, length(f - c)) * twinkle;
}

// ---- the sky ---------------------------------------------------------------

[[ stitchable ]] half4 weatherSky(float2 position, float4 bounds, float t,
                                  half4 top, half4 bottom,
                                  float coverage, float darkness, float rain, float snow,
                                  float fog, float storm, float night, float dim) {
    float2 uv = (position - bounds.xy) / bounds.zw;          // 0..1, y down
    float2 centered = uv * 2.0 - 1.0;
    float radius = length(centered);

    // The orb: lit from the upper left, darker at the limb, with a soft glow.
    float3 topColor = float3(top.rgb);
    float3 bottomColor = float3(bottom.rgb);
    float diagonal = clamp(dot(uv - float2(0.15, 0.0), normalize(float2(0.7, 1.0))) / 1.2, 0.0, 1.0);
    float3 sky = mix(topColor, bottomColor, diagonal);
    float sheen = exp(-length(uv - float2(0.34, 0.28)) * 3.2);
    sky += sheen * 0.10 * (1.0 - night) * (1.0 - coverage);
    sky *= mix(1.0, 0.88, pow(radius, 3.0));

    // Stars on a clear night, hidden by cloud.
    float stars = starField(uv, t) * night;

    // Lightning timing.
    float cycle = 0.0, local = 0.0;
    float flash = storm > 0.01 ? lightningFlash(t, cycle, local) * storm : 0.0;

    // Two cloud decks: a slow, soft far one and a nearer, faster, sharper one.
    CloudSample far = cloudLayer(uv, t, 1.4, 0.010, coverage * 0.95, darkness * 0.8, night,
                                 flash * 0.6, float2(3.0, 1.0));
    CloudSample near = cloudLayer(uv, t, 2.1, 0.022, coverage, darkness, night,
                                  flash, float2(-7.0, 4.0));

    float3 color = sky + stars * (1.0 - far.density) * 0.9;
    color = mix(color, far.color, far.density * 0.85);
    // Bolts strike behind the near deck.
    color += bolt(uv, cycle, flash) * float3(0.85, 0.88, 1.0) * (1.0 - near.density * 0.6);
    color = mix(color, near.color, near.density);

    // Rain: three depths, the nearest longest and brightest.
    if (rain > 0.01) {
        float speed = mix(1.0, 1.6, clamp(rain - 1.0, 0.0, 1.0) * 2.5);
        float streaks = rainLayer(uv, t, 46.0, 5.0, 9.0 * speed, 0.0) * 0.30
                      + rainLayer(uv, t, 30.0, 3.5, 7.0 * speed, 11.0) * 0.45
                      + rainLayer(uv, t, 18.0, 2.2, 5.0 * speed, 23.0) * 0.6;
        float3 drop = mix(float3(0.85, 0.88, 0.94), float3(0.55, 0.6, 0.7), night);
        color = mix(color, drop, clamp(streaks * min(rain, 1.0), 0.0, 1.0));
        // Curtain of rain greying the lower sky.
        color = mix(color, float3(0.62, 0.66, 0.72) * mix(1.0, 0.45, night),
                    smoothstep(0.35, 1.0, uv.y) * 0.25 * min(rain, 1.0));
    }

    // Snow: three depths, near flakes bigger, softer and faster.
    if (snow > 0.01) {
        float flakes = snowLayer(uv, t, 22.0, 0.9, 0.10, 0.0) * 0.55
                     + snowLayer(uv, t, 14.0, 0.7, 0.13, 17.0) * 0.8
                     + snowLayer(uv, t, 8.0, 0.55, 0.16, 31.0);
        color = mix(color, float3(1.0, 1.0, 1.0) * mix(1.0, 0.75, night), clamp(flakes * snow, 0.0, 1.0));
    }

    // Fog: horizontal banks drifting at two speeds over a milky veil.
    if (fog > 0.01) {
        float banks = fbm(float2(uv.x * 1.8 + t * 0.035, uv.y * 7.0), 5) * 0.6
                    + fbm(float2(uv.x * 3.2 - t * 0.05, uv.y * 11.0 + 3.0), 4) * 0.4;
        float3 mist = mix(float3(0.93, 0.94, 0.95), float3(0.42, 0.45, 0.50), night);
        float veil = 0.35 + 0.55 * smoothstep(0.35, 0.75, banks);
        veil *= mix(0.7, 1.0, smoothstep(0.0, 0.8, uv.y));
        color = mix(color, mist, clamp(veil * fog, 0.0, 1.0));
    }

    // A storm briefly lights the whole porthole.
    color += flash * 0.18;

    color *= dim;
    return half4(half3(clamp(color, 0.0, 1.0)), 1.0h);
}
