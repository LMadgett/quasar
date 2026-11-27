shader_type spatial;
render_mode unshaded, blend_add, cull_disabled, depth_draw_never;

uniform float inner_radius = 0.06;
uniform float outer_radius = 2.6;
uniform float time_sec = 0.0;
uniform float brightness = 1.15;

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
    // Local XZ coordinates on the disk quad (mesh size = outer_radius * 2).
    vec2 xz = (UV - 0.5) * 2.0 * outer_radius;
    float r = length(xz);

    if (r < inner_radius * 0.9 || r > outer_radius) {
        discard;
    }

    float angle = atan(xz.y, xz.x);
    // Differential Keplerian shear: inner rings rotate much faster than outer rings.
    float omega = 1.6 / pow(max(r, inner_radius), 1.35);
    float swirl_angle = angle + time_sec * omega * 0.25;

    float n1 = noise(vec2(r * 7.5, swirl_angle * 2.0));
    float n2 = noise(vec2(r * 18.0 - time_sec * 0.3, swirl_angle * 4.0));
    float filaments = 0.55 + 0.45 * (n1 * 0.65 + n2 * 0.35);

    // Radial falloff: bright hot inner rim, smooth fade to outer edge.
    float inner_fade = smoothstep(inner_radius * 0.9, inner_radius * 1.25, r);
    float outer_fade = pow(1.0 - smoothstep(inner_radius, outer_radius, r), 1.7);
    float radial_heat = clamp(1.0 - (r - inner_radius) / (outer_radius - inner_radius), 0.0, 1.0);
    radial_heat = pow(radial_heat, 1.8);

    // Relativistic Doppler beaming: approaching side brighter & bluer, receding side dimmer.
    vec3 world_pos = (MODEL_MATRIX * vec4(xz.x, 0.0, xz.y, 1.0)).xyz;
    vec3 tangent_world = normalize((MODEL_MATRIX * vec4(-xz.y, 0.0, xz.x, 0.0)).xyz);
    vec3 to_cam = normalize(CAMERA_POSITION_WORLD - world_pos);
    float doppler = dot(tangent_world, to_cam);
    float beaming = clamp(1.0 + 0.42 * doppler, 0.55, 1.55);

    vec3 outer_col = vec3(0.75, 0.16, 0.04);
    vec3 mid_col = vec3(1.0, 0.58, 0.18);
    vec3 inner_col = vec3(0.85, 0.92, 1.0);
    vec3 col = mix(outer_col, mid_col, smoothstep(0.0, 0.45, radial_heat));
    col = mix(col, inner_col, smoothstep(0.45, 1.0, radial_heat));

    float alpha = inner_fade * outer_fade * filaments * 0.52;
    ALBEDO = col * brightness * beaming * (0.6 + 1.4 * radial_heat);
    ALPHA = clamp(alpha, 0.0, 1.0);
}
