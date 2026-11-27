shader_type spatial;
render_mode unshaded, cull_front, depth_draw_never, depth_test_disabled;

uniform sampler2D screen_texture : hint_screen_texture, filter_linear_mipmap;
uniform sampler2D depth_texture : hint_depth_texture, filter_nearest;

uniform float shadow_radius = 0.04;
uniform float outer_radius = 0.30;
uniform float lens_strength = 0.72;
uniform vec4 photon_ring_color : source_color = vec4(1.0, 0.84, 0.52, 1.0);

void fragment() {
    vec3 bh_view = (VIEW_MATRIX * vec4(NODE_POSITION_WORLD, 1.0)).xyz;
    vec3 ray_dir = normalize(VERTEX);
    float t_closest = dot(bh_view, ray_dir);
    if (t_closest <= 0.0) {
        discard;
    }

    vec3 closest_pt = ray_dir * t_closest;
    float b = length(closest_pt - bh_view);
    float u = b / max(shadow_radius, 0.0001);

    float outer_fade = 1.0 - smoothstep(outer_radius * 0.55, outer_radius, b);
    if (outer_fade <= 0.001) {
        discard;
    }

    // Check scene depth so foreground particles in front of the black hole are never occluded.
    float raw_depth = texture(depth_texture, SCREEN_UV).r;
    vec3 ndc = vec3(SCREEN_UV * 2.0 - 1.0, raw_depth);
    vec4 scene_view = INV_PROJECTION_MATRIX * vec4(ndc, 1.0);
    scene_view.xyz /= scene_view.w;
    float scene_dist = -scene_view.z;
    float bh_dist = -bh_view.z;

    if (scene_dist < bh_dist - shadow_radius * 0.75) {
        discard;
    }

    if (u < 1.0) {
        // Pitch-black event horizon shadow with a soft inner photon-ring edge.
        float edge_glow = smoothstep(0.92, 1.0, u);
        ALBEDO = photon_ring_color.rgb * 1.8 * edge_glow;
        ALPHA = 1.0;
    } else {
        // Compute screen-space radial direction from black hole center (aspect-corrected).
        vec4 bh_clip = PROJECTION_MATRIX * vec4(bh_view, 1.0);
        vec2 bh_uv = (bh_clip.xy / bh_clip.w) * 0.5 + 0.5;
        vec2 to_pixel = SCREEN_UV - bh_uv;
        float uv_dist = length(to_pixel);
        vec2 radial_uv = uv_dist > 0.00001 ? to_pixel / uv_dist : vec2(0.0);

        // Deflect light from behind the black hole outward around the photon sphere.
        float deflect = (lens_strength * outer_fade) / (u * u + 0.08);
        vec2 warped_uv = clamp(SCREEN_UV - radial_uv * deflect * uv_dist, vec2(0.001), vec2(0.999));
        vec3 lensed_bg = texture(screen_texture, warped_uv).rgb;

        float ring_band = exp(-pow((u - 1.03) * 14.0, 2.0));
        float halo_band = exp(-pow((u - 1.14) * 4.0, 2.0)) * 0.28;
        vec3 photon = photon_ring_color.rgb * (ring_band * 2.2 + halo_band);

        ALBEDO = lensed_bg + photon;
        ALPHA = outer_fade;
    }
}
