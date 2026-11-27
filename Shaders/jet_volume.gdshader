shader_type spatial;
render_mode unshaded, blend_add, cull_front, depth_draw_never, depth_test_disabled;

// Optically thin synchrotron-like raymarch through the (R, |z|) jet simulation textures.
// data.r = jet-fraction * pressure^1.8 (emissivity), data.g = plasma age, data.b = jet fraction, data.a = density
uniform sampler2D data : filter_linear, repeat_disable;
uniform vec2 extent = vec2(25.6, 89.6);   // R_max, z_max [scene units]
// stretched simulation grid: face_i = d0 * (g^i - 1) / (g - 1)
uniform vec2 d0 = vec2(0.05, 0.1);
uniform vec2 growth = vec2(1.05, 1.035);
uniform vec2 ncell = vec2(67.0, 101.0);
uniform float gain = 1.0;                 // 1 / (smoothed peak emissivity)
uniform float contrast = 0.9;
uniform float brightness = 2.2;
uniform float cool_time = 300.0;          // radiative ageing time in simulation units

varying vec3 lpos;

// continuous cell index of a physical coordinate on the stretched axis, and the local cell width there
vec2 cell_index(vec2 x) {
    return log(1.0 + x * (growth - 1.0) / d0) / log(growth);
}

void vertex() {
    lpos = VERTEX;
}

void fragment() {
    vec3 cam = (inverse(MODEL_MATRIX) * vec4(CAMERA_POSITION_WORLD, 1.0)).xyz;
    vec3 dir = lpos - cam;
    float dist = length(dir);
    dir /= dist;

    vec3 bmax = vec3(extent.x, extent.y, extent.x);
    vec3 inv = 1.0 / dir;
    vec3 t0 = (-bmax - cam) * inv;
    vec3 t1 = (bmax - cam) * inv;
    vec3 tn = min(t0, t1);
    vec3 tf = max(t0, t1);
    float tmin = max(max(max(tn.x, tn.y), tn.z), 0.0);
    float tmax = min(min(min(tf.x, tf.y), tf.z), dist + 0.01);

    vec3 acc = vec3(0.0);
    if (tmax > tmin) {
        float len = tmax - tmin;
        const int MAXI = 360;
        float t = tmin;
        for (int i = 0; i < MAXI; i++) {
            if (t >= tmax) break;
            vec3 p = cam + dir * t;
            vec2 x = vec2(length(p.xz), abs(p.y));
            vec2 idx = cell_index(x);
            // step = ~0.7 of the local cell size, but always finishing the ray within MAXI samples
            vec2 cw = d0 * pow(growth, idx);
            float ds = max(0.7 * min(cw.x, cw.y), (tmax - t) / float(MAXI - i));
            if (idx.x < ncell.x && idx.y < ncell.y) {
                vec4 d = textureLod(data, idx / ncell, 0.0);
                float j = pow(max(d.r * gain, 0.0), contrast);
                float a = clamp(d.g / cool_time, 0.0, 1.0);
                // young, energetic plasma is yellow-white; spectral ageing steepens it to orange then red
                vec3 young = vec3(1.0, 0.86, 0.50);
                vec3 old = vec3(0.95, 0.14, 0.03);
                vec3 col = mix(young, old, pow(a, 0.6));
                col = mix(col, vec3(1.0, 0.97, 0.88), clamp(j - 0.6, 0.0, 0.5));
                acc += col * j * exp(-1.4 * a) * ds;
            }
            t += ds;
        }
    }
    ALBEDO = acc * brightness * 0.25;
    ALPHA = 1.0;
}
