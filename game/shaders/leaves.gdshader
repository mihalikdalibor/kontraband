// Lístie a ihličie stromov: alfa výrez textúry s vyhladením okrajov (alpha to coverage), presvitanie, biele listy sa násobia
// farbou druhu (jesenná hnedooranžová) a každý strom má o niečo iný jas. Normály sa z polovice ohýbajú od osi kmeňa, aby koruna
// nebola škvrnitá, a spodok koruny je tmavší. Vietor ohýba korunu od päty k vrcholu rovnako ako kôru v bark.gdshader.
// Normálová mapa sa nepoužíva: stálo by to dotyčnice vo všetkých vrcholoch a pri ohnutých normálach by sa detail stratil.
// Používa ho TreeModels pre TreeStand aj Undergrowth; rastliny podrastu majú foliage.gdshader.
shader_type spatial;
render_mode cull_disabled, alpha_to_coverage;

#include "res://shaders/wind.gdshaderinc"

uniform sampler2D albedo_tex : source_color, filter_linear_mipmap, repeat_enable;
uniform vec3 leaf_tint : source_color = vec3(1.0);
uniform float alpha_cut = 0.4;
uniform float alpha_edge = 0.1;
// Výška modelu a výška koruny (od spodných po horné listy) v osiach siete (m).
uniform float model_height = 12.0;
uniform float crown_base = 3.0;
uniform float crown_top = 12.0;
// Podiel normály od osi kmeňa (0 až 1).
uniform float normal_spread = 0.5;
// O koľko je spodok koruny tmavší než vrch (0 až 1).
uniform float crown_shade = 0.4;
// Najväčší výkyv vrcholu vo vetre vo svete (m) a chvenie listov (m).
uniform float wind_strength = 0.1;
uniform float flutter_strength = 0.025;
uniform float translucency = 0.35;
// O koľko sa jas stromov môže líšiť (podiel, 0.12 = ±12 %).
uniform float brightness_spread = 0.12;

varying float v_shade;
varying float v_crown;

float hash12(vec2 p) {
    return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453);
}

void vertex() {
    vec3 origin = MODEL_MATRIX[3].xyz;
    // Jas podľa polohy päty, zaokrúhlenej na celé metre: stojaci strom v MultiMesh aj ten istý padajúci majú rovnakú hodnotu,
    // aj keď sa poloha päty vo float líši o zlomok milimetra.
    v_shade = 1.0 + brightness_spread * (2.0 * hash12(floor(origin.xz)) - 1.0);
    v_crown = clamp((VERTEX.y - crown_base) / max(crown_top - crown_base, 0.1), 0.0, 1.0);

    // Normála sa z polovice ohne od osi kmeňa, vo výške koruny vodorovne, nad jej stredom šikmo nahor.
    vec3 away = normalize(vec3(VERTEX.x, (v_crown - 0.5) * 0.8 * max(length(VERTEX.xz), 0.5), VERTEX.z) + vec3(1e-4, 0.0, 0.0));
    vec3 normal = normalize(mix(NORMAL, away, normal_spread));
    NORMAL = normal;

    float h = clamp(VERTEX.y / model_height, 0.0, 1.0);
    // Výkyv koruny je rovnaký ako u kôry (rovnaká sila, rýchlosť a poloha), inak by sa listy odtrhli od vetiev.
    vec2 sway_xz = wind_sway(origin.xz, wind_strength, 1.1);
    vec3 sway = vec3(sway_xz.x, 0.0, sway_xz.y) * h * h;
    // Výkyv je vo svete; do osí siete sa prepočíta späť (báza inštancie je otočenie a mierka).
    mat3 basis = mat3(MODEL_MATRIX);
    vec3 axis_scale = vec3(dot(basis[0], basis[0]), dot(basis[1], basis[1]), dot(basis[2], basis[2]));
    VERTEX += (transpose(basis) * sway) / max(axis_scale, vec3(1e-4));
    // Chvenie listov po normále, v osiach siete; vo vetre silnejšie, najviac dvojnásobne (tlak vetra sa obmedzí na 2).
    float phase = dot(origin.xz, vec2(0.17, 0.13));
    float flutter = flutter_strength * min(wind_push(origin.xz), 2.0);
    VERTEX += normal * flutter * h * sin(TIME * 3.7 + dot(VERTEX, vec3(2.9, 2.3, 3.7)) + phase);
}

void fragment() {
    vec4 albedo = texture(albedo_tex, UV);
    vec3 colour = albedo.rgb * leaf_tint * v_shade;
    ALBEDO = colour;
    ALPHA = albedo.a;
    ALPHA_SCISSOR_THRESHOLD = alpha_cut;
    ALPHA_ANTIALIASING_EDGE = alpha_edge;
    ALPHA_TEXTURE_COORDINATE = UV * vec2(textureSize(albedo_tex, 0));
    ROUGHNESS = 0.8;
    METALLIC = 0.0;
    SPECULAR = 0.3;
    // Pri MSAA sa varying môže vyextrapolovať mimo trojuholníka, preto sa obmedzí.
    AO = mix(1.0 - crown_shade, 1.0, clamp(v_crown, 0.0, 1.0));
    AO_LIGHT_AFFECT = 0.6;
    BACKLIGHT = colour * translucency;
}
