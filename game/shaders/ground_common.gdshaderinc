// Spoločný vzhľad zeme podľa polohy vo svete. Používa ho pôvodná sieť (ground.gdshader) aj jemné bloky
// (ground_chunk.gdshader), takže na hranici bloku sa farba ani lesk nezmenia.

// Farba povrchu z mapy 401 × 401 (jeden pixel na vrchol mriežky).
uniform sampler2D colour_map : source_color, filter_linear_mipmap, repeat_disable;
// Druhá mapa: r = vlhkosť (0 až 1), g = mäkká zem (1) alebo pevný povrch (0).
uniform sampler2D soil_map : filter_linear_mipmap, repeat_disable;
// Šum: rg = sklon (0.5 je rovno), b = výška. Opakuje sa.
uniform sampler2D detail_map : filter_linear_mipmap_anisotropic, repeat_enable;

uniform vec2 map_origin = vec2(-200.0);
uniform float map_size = 401.0;
// Drsnosť suchého povrchu; klzká plocha je lesklejšia.
uniform float base_roughness = 0.95;

// Perióda textúry šumu vo svete (m): hrubý šum má útvary asi 1.5 m, jemný asi 0.25 m.
const float COARSE_PERIOD = 23.0;
const float FINE_PERIOD = 3.9;
// Jemný šum je otočený, aby sa nekryl s hrubým.
const mat2 FINE_TURN = mat2(vec2(0.8, 0.6), vec2(-0.6, 0.8));
// Hnedé blato, sRGB.
const vec3 MUD_COLOUR = vec3(0.20, 0.145, 0.10);

// albedo, roughness a normal_out (vo svete) z polohy, normály (vo svete), zmeny výšky a rozbahnenia.
void ground_look(
        vec3 world, vec3 normal_in, float dh, float kneading,
        out vec3 albedo, out float roughness, out float specular, out vec3 normal_out) {
    vec2 uv = (world.xz - map_origin + 0.5) / map_size;
    vec3 base = texture(colour_map, uv).rgb;
    vec2 soil = texture(soil_map, uv).rg;
    float moisture = soil.r;
    float soft = soil.g;

    // Mokrá zem je tmavšia a lesklejšia.
    float wet = soft * smoothstep(0.55, 0.8, moisture);
    // Zmena výšky o 1 cm alebo rozbahnenie 0.25 sa ešte neprejaví; suchá tráva dostane skôr tmavšiu stopu než hnedú čiaru.
    float churn = max(smoothstep(0.25, 0.7, kneading), smoothstep(0.01, 0.04, abs(dh)));
    float mud = soft * churn * mix(0.15, 1.0, smoothstep(0.15, 0.45, moisture));

    vec4 coarse = texture(detail_map, world.xz / COARSE_PERIOD);
    vec4 fine = texture(detail_map, (FINE_TURN * world.xz) / FINE_PERIOD);
    vec2 slope = (coarse.xy * 2.0 - 1.0) * 0.35 + ((fine.xy * 2.0 - 1.0) * FINE_TURN) * 0.25;
    // Rozbahnený a mokrý povrch je hladší (jemný šum na lesklom povrchu by iskril).
    slope *= mix(1.0, 0.3, mud) * mix(1.0, 0.5, wet);

    vec3 colour = base * mix(1.0, 0.6, wet);
    colour *= 1.0 + 0.22 * (coarse.b - 0.5) + 0.12 * (fine.b - 0.5);
    colour *= 1.0 - 0.25 * churn * soft;
    colour = mix(colour, pow(MUD_COLOUR, vec3(2.2)) * (0.85 + 0.3 * coarse.b), mud);
    albedo = colour;

    roughness = mix(base_roughness, 0.38, wet);
    roughness = mix(roughness, mix(0.8, 0.25, smoothstep(0.3, 0.8, moisture)), mud);
    // Lesk mokrej zeme odráža iba tlmenú oblohu, preto slabší odraz, aby blato nebolo sivé.
    specular = mix(0.5, 0.3, max(wet, mud));

    normal_out = normalize(vec3(normal_in.x - slope.x, normal_in.y, normal_in.z - slope.y));
}
