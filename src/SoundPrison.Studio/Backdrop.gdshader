shader_type canvas_item;
render_mode unshaded;

uniform vec3 tint : source_color = vec3(0.29, 0.11, 0.53);
uniform float energy = 0.0;
uniform float freedom = 0.0;
uniform float clock = 0.0;
uniform vec2 focus = vec2(0.5, 0.45);
uniform vec2 size_px = vec2(1080.0, 1920.0);

float grain(vec2 st) {
    return fract(sin(dot(st, vec2(37.193, 91.747))) * 9158.18);
}

void fragment() {
    vec2 p = (UV - vec2(0.50, 0.454)) * vec2(1.0, size_px.y / size_px.x);
    float r = length(p);
    float fog = exp(-2.85 * r * r);
    float ribbon = exp(-12.0 * pow(p.y + 0.36 * p.x + 0.12 * sin(p.x * 7.0), 2.0));
    float halo = exp(-65.0 * pow(r - 0.40, 2.0));
    vec3 out_color = vec3(0.013, 0.008, 0.029) + tint * (0.12 * fog + 0.045 * ribbon * fog
        + 0.025 * halo + 0.024 * energy * fog + 0.09 * freedom * fog);
    vec2 flight = (UV - focus) * vec2(1.0, size_px.y / size_px.x);
    float thread = flight.y + 0.22 * sin(flight.x * 4.2 + clock * 0.38);
    float veil = exp(-24.0 * thread * thread) * exp(-2.2 * dot(flight, flight));
    float strands = pow(0.50 + 0.50 * sin(thread * 56.0 - clock * 1.7 + 1.2 * sin(flight.x * 7.0)), 4.0);
    float core = exp(-17.0 * dot(flight, flight));
    out_color += freedom * (vec3(0.096, 0.058, 0.21) * veil * (0.29 + 0.50 * strands)
        + vec3(0.099, 0.044, 0.104) * core * (0.45 + 0.26 * energy));
    out_color += vec3(grain(floor(UV * size_px)) - 0.5) * 0.011;
    COLOR = vec4(out_color, 1.0);
}
