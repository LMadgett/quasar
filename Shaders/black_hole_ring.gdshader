shader_type spatial;
render_mode unshaded, blend_add, cull_front, depth_draw_never;

uniform vec4 rim_color : source_color = vec4(1.0, 0.72, 0.35, 1.0);
uniform float rim_power : hint_range(1.0, 8.0) = 3.2;
uniform float intensity : hint_range(0.0, 8.0) = 2.6;

void fragment() {
    float fresnel = pow(1.0 - abs(dot(normalize(NORMAL), normalize(VIEW))), rim_power);
    ALBEDO = rim_color.rgb * intensity * fresnel;
    ALPHA = clamp(fresnel * rim_color.a, 0.0, 1.0);
}
