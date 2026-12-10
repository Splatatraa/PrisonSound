shader_type canvas_item;
render_mode unshaded, blend_add;

uniform vec2 size_px;
uniform vec2 origin_px;
uniform int band_count;
uniform bool cavern = false;
uniform vec4 shape[8];
uniform vec4 tone[8];
uniform vec2 release_px;
uniform float release_age = -5.0;
uniform float release_final = 0.0;
uniform float wave_strength = 0.8;
uniform float energy = 0.0;
uniform float glow = 0.8;

float line_pattern(float radius, float inner, float outer, float layers, float unit) {
    float actual = (outer - inner) / max(layers, 1.0);
    float grouping = max(0.0, log2(2.55 * unit / max(actual, 0.00001)));
    float step_px = max(0.25, actual * exp2(floor(grouping)));
    float a = abs(fract((radius - inner) / step_px) - 0.5) * step_px;
    float b = abs(fract((radius - inner) / (step_px * 2.0)) - 0.5) * step_px * 2.0;
    float line_a = 1.0 - smoothstep(0.24 * unit, 1.15 * unit + 0.48, a);
    float line_b = 1.0 - smoothstep(0.28 * unit, 1.30 * unit + 0.48, b);
    return mix(line_a, line_b, smoothstep(0.0, 1.0, fract(grouping)));
}

float opening_edge(vec4 ring, float radius, float angle) {
    float offset = abs(mod(angle - ring.z + PI, TAU) - PI);
    return (offset - ring.w * 0.5) * max(radius, 1.0);
}

vec3 cavern_light(float radius, float angle, float unit, float wave) {
    float inside = shape[0].x;
    float exterior = shape[band_count - 1].y;
    float silhouette = smoothstep(inside - 0.8, inside + 0.8, radius) *
        (1.0 - smoothstep(exterior - 0.8, exterior + 1.0, radius));
    if (silhouette < 0.001) return vec3(0.0);

    float layers = 0.0;
    vec3 color = tone[0].rgb;
    float solid = 1.0, openness = 0.0, cyan = 0.0;
    for (int i = 0; i < 8; i++) {
        if (i >= band_count) break;
        layers += tone[i].w;
        vec4 band = shape[i];
        float edge = opening_edge(band, radius, angle);
        if (radius >= band.x - 0.8 && radius <= band.y + 0.8) {
            color = tone[i].rgb;
            openness = smoothstep(0.0, 0.008, band.w) * (1.0 - smoothstep(-0.55, 0.55, edge));
            cyan = smoothstep(0.0, 0.04, band.w) * exp(-abs(edge) / (3.4 * unit));
        } else if (i > 0 && radius > shape[i - 1].y + 0.8 && radius < band.x - 0.8) {
            vec4 previous = shape[i - 1];
            float blend = smoothstep(previous.y, band.x, radius);
            float other_edge = opening_edge(previous, radius, angle);
            color = mix(tone[i - 1].rgb, tone[i].rgb, blend);
            float previous_gap = smoothstep(0.0, 0.008, previous.w) * (1.0 - smoothstep(-1.3, 1.3, other_edge));
            float next_gap = smoothstep(0.0, 0.008, band.w) * (1.0 - smoothstep(-1.3, 1.3, edge));
            openness = mix(previous_gap, next_gap, blend);
            solid = 1.0 - 0.30 * sin(PI * blend);
        }
    }

    float spacing = max(0.00001, (exterior - inside) / max(1.0, layers));
    float level = max(0.0, log2(5.2 * unit / spacing));
    spacing *= exp2(floor(level));
    float phase = (radius - inside) / spacing;
    float fine = 1.0 - smoothstep(0.07, 0.29, abs(fract(phase) - 0.5));
    float coarse = 1.0 - smoothstep(0.04, 0.23, abs(fract(phase * 0.5) - 0.5));
    float striation = mix(fine, coarse, smoothstep(0.0, 1.0, fract(level)));
    float gradation = 0.76 + 0.15 * cos(angle - 2.15) + 0.09 * cos(angle * 2.0 + 1.4);
    float illumination = (0.075 + striation * (0.67 + 0.36 * wave)) * gradation * (1.0 + 0.22 * energy);
    vec3 rim = mix(color, vec3(0.36, 0.80, 1.0), 0.74) * cyan * (0.23 + 0.16 * glow);
    return (color * illumination * solid * (1.0 - 0.96 * openness) + rim) * silhouette;
}

vec3 band_light(float radius, float angle, float unit, float wave) {
    vec3 out_light = vec3(0.0);
    for (int i = 0; i < 8; i++) {
        if (i >= band_count) break;
        vec4 band = shape[i];
        float signed_distance = max(band.x - radius, radius - band.y);
        float mask = 1.0 - smoothstep(-0.48, 0.58, signed_distance);
        float halo = exp(-max(0.0, signed_distance) / (3.2 * unit)) * 0.085 * glow;
        if (mask + halo < 0.001) continue;

        float edge_dist = opening_edge(band, radius, angle);
        float sector = band.w > 0.00001 ? smoothstep(-0.55, 0.55, edge_dist) : 1.0;
        float edge_glow = band.w > 0.015 ? exp(-abs(edge_dist) / (5.8 * unit)) * 0.57 * glow : 0.0;
        float stripes = line_pattern(radius, band.x, band.y, tone[i].w, unit);
        float rims = exp(-abs(signed_distance) / (1.7 * unit));
        float bend = 0.68 + 0.20 * cos(angle - 2.05) + 0.13 * cos(angle * 2.0 + 1.4);
        vec3 color = tone[i].rgb;
        float value = (0.047 + stripes * (0.69 + 0.36 * wave) + rims * 0.23) * bend;
        value *= 1.0 + energy * 0.13;
        out_light += color * (value * mask + halo) * sector;
        out_light += mix(color, vec3(0.39, 0.76, 1.0), 0.67) * (mask + halo) * edge_glow;
        out_light += vec3(0.28, 0.52, 0.78) * wave * stripes * mask * sector * 0.46;
    }

    // Low-contrast field lines continue through the transparent chambers.
    float field = 1.0 - smoothstep(0.21, 0.9, abs(fract(radius / (4.8 * unit)) - 0.5) * 4.8);
    float corridor = 1.0;
    for (int i = 0; i < 8; i++) {
        if (i >= band_count) break;
        vec4 band = shape[i];
        if (band.w > 0.02) {
            float delta = abs(mod(angle - band.z + PI, TAU) - PI);
            float spread = max(band.x - 18.0 * unit - radius, radius - band.y - 36.0 * unit);
            if (spread < 0.0) corridor *= smoothstep(band.w * 0.35, band.w * 0.62, delta);
        }
    }
    float field_mask = smoothstep(shape[0].x * 0.65, shape[0].x, radius) *
        (1.0 - smoothstep(shape[band_count - 1].y, shape[band_count - 1].y + 22.0 * unit, radius));
    out_light += vec3(0.070, 0.078, 0.196) * field * field_mask * corridor * (0.64 + wave * 0.8);
    return out_light;
}

void fragment() {
    vec2 pixel = UV * size_px;
    vec2 local = pixel - origin_px;
    float radius = length(local);
    float angle = atan(local.y, local.x);
    float unit = max(0.33, size_px.x / 1080.0);
    float front = length(pixel - release_px) - max(release_age, 0.0) * mix(300.0, 435.0, release_final) * unit;
    float wave = exp(-abs(front) / (32.0 * unit)) * exp(-max(release_age, 0.0) * 1.45)
        * step(0.0, release_age) * wave_strength;
    vec3 light = cavern ? cavern_light(radius, angle, unit, wave) : band_light(radius, angle, unit, wave);
    COLOR = vec4(light, 1.0);
}
