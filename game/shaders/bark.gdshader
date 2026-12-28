// Kôra stromov a kríkov: textúra a normála z podkladu, dolných 1.2 m kmeňa je tmavší a zelenší mach podľa šumu, každý strom
// má o niečo iný jas a vietor ohýba kmeň od koruny (rovnako ako lístie v leaves.gdshader, aby sa vetvy a listy nerozišli).
// Používa ho TreeModels pre TreeStand aj Undergrowth.
shader_type spatial;

#include "res://shaders/wind.gdshaderinc"

uniform sampler2D albedo_tex : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D normal_tex : hint_normal, filter_linear_mipmap, repeat_enable;
// Farba, ktorou sa textúra násobí (svetlé kôry sú v lese tmavšie).
uniform vec3 bark_tint : source_color = vec3(1.0);
uniform float bark_roughness = 0.9;
// Výška machu nad pätou kmeňa (m) a jeho farba a sila.
uniform float moss_height = 1.2;
uniform vec3 moss_colour : source_color = vec3(0.30, 0.34, 0.18);
uniform float moss_amount = 0.5;
// Výška modelu v osiach siete (m); vietor sa s ňou zosilňuje od päty k vrcholu.
uniform float model_height = 12.0;
// Najväčší výkyv vrcholu vo vetre vo svete (m).
uniform float wind_strength = 0.1;
// O koľko sa jas stromov môže líšiť (podiel, 0.08 = ±8 %).
uniform float brightness_spread = 0.08;

varying float v_height;
varying float v_shade;

float hash12(vec2 p) {
    return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453);
}

float value_noise(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash12(i), hash12(i + vec2(1.0, 0.0)), f.x), mix(hash12(i + vec2(0.0, 1.0)), hash12(i + vec2(1.0, 1.0)), f.x), f.y);
}

void vertex() {
    vec3 origin = MODEL_MATRIX[3].xyz;
    // Jas podľa polohy päty, zaokrúhlenej na celé metre: stojaci strom v MultiMesh aj ten istý padajúci majú rovnakú hodnotu,
    // aj keď sa poloha päty vo float líši o zlomok milimetra.
    v_shade = 1.0 + brightness_spread * (2.0 * hash12(floor(origin.xz)) - 1.0);
    // Výška nad pätou vo svete (m), zo siete a mierky inštancie.
    v_height = VERTEX.y * length(MODEL_MATRIX[1].xyz);

    float h = clamp(VERTEX.y / model_height, 0.0, 1.0);
    vec2 sway_xz = wind_sway(origin.xz, wind_strength, 1.1);
    vec3 sway = vec3(sway_xz.x, 0.0, sway_xz.y) * h * h;
    // Výkyv je vo svete; do osí siete sa prepočíta späť (báza inštancie je otočenie a mierka).
    mat3 basis = mat3(MODEL_MATRIX);
    vec3 axis_scale = vec3(dot(basis[0], basis[0]), dot(basis[1], basis[1]), dot(basis[2], basis[2]));
    VERTEX += (transpose(basis) * sway) / max(axis_scale, vec3(1e-4));
}

void fragment() {
    vec3 colour = texture(albedo_tex, UV).rgb * bark_tint * v_shade;
    // Mach: hranica sa podľa šumu mení medzi 70 % a 100 % výšky machu, vo vnútri je škvrnitý. Nad machom sa šum nepočíta.
    float moss = 0.0;
    if (v_height < moss_height) {
        float edge = moss_height * mix(0.7, 1.0, value_noise(UV * vec2(9.0, 4.0)));
        moss = 1.0 - smoothstep(0.15 * edge, edge, v_height);
        moss *= mix(0.45, 1.0, value_noise(UV * vec2(23.0, 11.0) + 5.0));
        colour = mix(colour, moss_colour, clamp(moss * moss_amount, 0.0, 1.0));
    }

    ALBEDO = colour;
    ROUGHNESS = mix(bark_roughness, 1.0, moss);
    METALLIC = 0.0;
    SPECULAR = 0.2;
    NORMAL_MAP = texture(normal_tex, UV).rgb;
}
