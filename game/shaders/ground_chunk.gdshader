// Jemný blok zeme 4 × 4 m: spoločná plochá sieť 65 × 65 vrcholov, výška a zmeny sú z textúry 67 × 67
// (výška vo svete, zmena výšky, rozbahnenie, vlhkosť; jeden okraj naviac na každej strane kvôli normále).
shader_type spatial;

#include "res://shaders/ground_common.gdshaderinc"

uniform sampler2D height_map : filter_nearest, repeat_disable;

// Bunka jemnej mriežky (m).
const float CELL = 0.0625;
// Najvyšší index textúry, od ktorého sa ešte dá čítať okolie 4 × 4.
const float LAST_BASE = 64.0;

varying vec3 v_world;
varying vec2 v_local;
varying float v_kneading;

void vertex() {
    // Vrchol (i, j) je v textúre na (i + 1, j + 1).
    ivec2 t = ivec2(floor(VERTEX.xz / CELL + 0.5)) + ivec2(1);
    vec4 centre = texelFetch(height_map, t, 0);
    v_local = VERTEX.xz;
    VERTEX.y = centre.x;
    v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    v_kneading = centre.z;
}

// Váhy kubickej (Catmull-Rom) interpolácie štyroch vzoriek: v = hodnota, d = sklon podľa t.
void cubic_weights(float t, out vec4 v, out vec4 d) {
    float t2 = t * t;
    float t3 = t2 * t;
    v = 0.5 * vec4(-t3 + 2.0 * t2 - t, 3.0 * t3 - 5.0 * t2 + 2.0, -3.0 * t3 + 4.0 * t2 + t, t3 - t2);
    d = 0.5 * vec4(-3.0 * t2 + 4.0 * t - 1.0, 9.0 * t2 - 10.0 * t, -9.0 * t2 + 8.0 * t + 1.0, 3.0 * t2 - 2.0 * t);
}

// Zmena výšky Dh a jej sklon v mieste bloku: hladká plocha cez okolie 4 × 4, nie po 6 cm schodoch.
// x = Dh, y a z = sklon podľa x a z.
vec3 change_field(vec2 local) {
    vec2 position = local / CELL + 1.0;
    vec2 base = min(floor(position), vec2(LAST_BASE));
    vec2 t = position - base;
    ivec2 first = ivec2(base) - ivec2(1);
    vec4 value_x;
    vec4 slope_x;
    vec4 value_z;
    vec4 slope_z;
    cubic_weights(t.x, value_x, slope_x);
    cubic_weights(t.y, value_z, slope_z);
    vec3 field = vec3(0.0);
    for (int j = 0; j < 4; j++) {
        for (int i = 0; i < 4; i++) {
            float dh = texelFetch(height_map, first + ivec2(i, j), 0).y;
            field.x += dh * value_x[i] * value_z[j];
            field.y += dh * slope_x[i] * value_z[j];
            field.z += dh * value_x[i] * slope_z[j];
        }
    }
    field.yz /= CELL;
    return field;
}

void fragment() {
    // Normála: pôvodná sieť (aby sa na okraji bloku zhodovala) a sklon zmeny výšky.
    vec3 field = change_field(v_local);
    vec3 base = ground_base_normal(v_world.xz);
    vec3 world_normal = normalize(vec3(base.x / base.y - field.y, 1.0, base.z / base.y - field.z));
    vec3 albedo;
    float roughness;
    float specular;
    vec3 normal;
    ground_look(v_world, length(VERTEX), world_normal, field.x, v_kneading, albedo, roughness, specular, normal);
    ALBEDO = albedo;
    ROUGHNESS = roughness;
    SPECULAR = specular;
    NORMAL = normalize((VIEW_MATRIX * vec4(normal, 0.0)).xyz);
}
