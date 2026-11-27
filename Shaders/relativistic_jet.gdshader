shader_type spatial;
render_mode unshaded, blend_add, cull_disabled, depth_draw_never;

uniform float jet_power : hint_range(0.0, 3.0) = 0.0;
uniform float time_sec = 0.0;
uniform vec4 core_color : source_color = vec4(0.65, 0.85, 1.0, 1.0);
uniform vec4 outer_color : source_color = vec4(0.38, 0.52, 1.0, 1.0);

float hash(vec2 p) {
    return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453123);
}

float noise(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    vec2 u = f * f * (3.0 - 2.0 * f);
    return mix(
        mix(hash(i + vec2(0.0, 0.0)), hash(i + vec2(1.0, 0.0)), u.x),
        mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), u.x),
        u.y);
}

void fragment() {
    // UV.y goes 0 at tip (top) to 1 at base (bottom) on Godot CylinderMesh; invert so h=0 is base, h=1 is tip.
    float h = 1.0 - UV.y;
    float edge_fade = pow(abs(dot(normalize(NORMAL), normalize(VIEW))), 1.6);

    float base_fade = smoothstep(0.0, 0.06, h);
    float tip_fade = pow(1.0 - smoothstep(0.1, 1.0, h), 1.4);

    // Outward-moving relativistic plasma knots + helical twist.
    float flow = h * 10.0 - time_sec * 3.8;
    float n1 = noise(vec2(UV.x * 6.0 + h * 3.0, flow));
    float n2 = noise(vec2(UV.x * 12.0 - h * 2.0, flow * 1.7));
    float knots = 0.45 + 0.55 * (n1 * 0.6 + n2 * 0.4);

    vec3 col = mix(outer_color.rgb, core_color.rgb, edge_fade);
    float intensity = jet_power * edge_fade * base_fade * tip_fade * knots;

    ALBEDO = col * intensity * 2.4;
    ALPHA = clamp(intensity, 0.0, 1.0);
}
