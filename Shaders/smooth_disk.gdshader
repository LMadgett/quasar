shader_type spatial;
render_mode unshaded, blend_add, cull_disabled, depth_draw_never;

// Continuous accretion-disk surface reconstructed from the particles (see SmoothedDiskVisual.cs).
// data.r = local density contrast, data.g = temperature [K], data.b = rms scale height [scene units]
uniform sampler2D data : filter_linear, repeat_enable;
uniform float r_in = 0.03;
uniform float r_out = 3.0;
uniform float layer = 0.0;
uniform float layer_weight = 1.0;
uniform float spin_sign = 1.0;
uniform float intensity = 2.4;
uniform float tau_scale = 1.6;

varying vec2 vuv;
varying vec3 wpos;

vec3 temp_color(float T) {
    float t = clamp((T - 1500.0) / 22000.0, 0.0, 1.0);
    vec3 c0 = vec3(0.65, 0.12, 0.04);
    vec3 c1 = vec3(1.0, 0.45, 0.10);
    vec3 c2 = vec3(1.0, 0.90, 0.65);
    vec3 c3 = vec3(0.68, 0.86, 1.0);
    if (t < 0.35) return mix(c0, c1, t / 0.35);
    if (t < 0.7) return mix(c1, c2, (t - 0.35) / 0.35);
    return mix(c2, c3, (t - 0.7) / 0.3);
}

void vertex() {
    vuv = UV;
    float r = r_in * pow(r_out / r_in, UV.y);
    float phi = UV.x * 6.28318530718;
    float H = textureLod(data, UV, 0.0).b;
    VERTEX = vec3(r * cos(phi), layer * H * 1.2, r * sin(phi));
    wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
    vec4 d = texture(data, vuv);
    float cov = 1.0 - exp(-tau_scale * d.r);
    float phi = vuv.x * 6.28318530718;
    vec3 tang = spin_sign * vec3(-sin(phi), 0.0, cos(phi));
    float dop = dot(tang, normalize(CAMERA_POSITION_WORLD - wpos));
    float beaming = clamp(1.0 + 0.48 * dop, 0.45, 1.75);
    // fade the very inner / outer rim so the annulus has no hard edge
    float edge = smoothstep(0.0, 0.03, vuv.y) * (1.0 - smoothstep(0.93, 1.0, vuv.y));
    float boost = (d.g > 10000.0 ? 2.1 : 1.25) * beaming;
    ALBEDO = temp_color(d.g) * boost * intensity * 0.25 * cov * edge * layer_weight;
    ALPHA = 1.0;
}
