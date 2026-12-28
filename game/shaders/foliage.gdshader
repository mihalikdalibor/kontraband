// Listnaté rastliny podrastu (papraď, kríky, burina, žihľava, trsy trávy): alfa výrez textúry s vyhladením okrajov, presvitanie
// a jemný vietor. Farba sa podľa rastliny odsýti a posunie k jesennej žltohnedej. Používa ho Undergrowth; kamene a drevo
// majú materiál z glTF.
shader_type spatial;
render_mode cull_disabled, alpha_to_coverage;

uniform sampler2D albedo_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D normal_tex : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
// r = zakrytie svetla, g = drsnosť, b = kovovosť.
uniform sampler2D arm_tex : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;
uniform float alpha_cut = 0.4;
uniform float alpha_edge = 0.1;
// Výška rastliny v osiach siete (m); vietor sa s ňou zosilňuje od koreňa k vrcholu.
uniform float plant_height = 0.4;
// Najväčší výkyv vrcholu vo vetre vo svete (m).
uniform float wind_strength = 0.03;
uniform float saturation = 0.8;
uniform vec3 autumn_tint = vec3(1.3, 0.95, 0.5);
// Koľko rastlín sa posunie k jesennej farbe (0 až 1).
uniform float autumn_amount = 0.6;
uniform float translucency = 0.35;

varying float v_tint;

void vertex() {
    vec3 origin = MODEL_MATRIX[3].xyz;
    v_tint = fract(sin(dot(origin.xz, vec2(12.9898, 78.233))) * 43758.5453);

    float h = clamp(VERTEX.y / plant_height, 0.0, 1.0);
    float phase = dot(origin.xz, vec2(0.31, 0.23));
    vec2 gust = vec2(sin(TIME * 1.5 + phase), cos(TIME * 1.2 + phase * 1.3))
        + 0.3 * vec2(sin(TIME * 2.9 + phase * 2.1), cos(TIME * 2.4 + phase * 1.7));
    vec3 sway = vec3(gust.x, 0.0, gust.y) * wind_strength * h * h;
    // Výkyv je vo svete; do osí siete sa prepočíta späť (báza inštancie je otočenie a mierka).
    mat3 basis = mat3(MODEL_MATRIX);
    vec3 axis_scale = vec3(dot(basis[0], basis[0]), dot(basis[1], basis[1]), dot(basis[2], basis[2]));
    VERTEX += (transpose(basis) * sway) / max(axis_scale, vec3(1e-4));
}

void fragment() {
    vec4 albedo = texture(albedo_tex, UV);
    vec3 arm = texture(arm_tex, UV).rgb;
    float grey = dot(albedo.rgb, vec3(0.299, 0.587, 0.114));
    vec3 colour = mix(vec3(grey), albedo.rgb, saturation);
    colour = mix(colour, colour * autumn_tint, autumn_amount * smoothstep(0.35, 0.9, v_tint));
    ALBEDO = colour;
    ALPHA = albedo.a;
    ALPHA_SCISSOR_THRESHOLD = alpha_cut;
    ALPHA_ANTIALIASING_EDGE = alpha_edge;
    ALPHA_TEXTURE_COORDINATE = UV * vec2(textureSize(albedo_tex, 0));
    ROUGHNESS = clamp(arm.g, 0.3, 1.0);
    METALLIC = 0.0;
    AO = arm.r;
    AO_LIGHT_AFFECT = 0.5;
    NORMAL_MAP = texture(normal_tex, UV).rgb;
    BACKLIGHT = colour * translucency;
}
