// Jemný blok zeme 4 × 4 m: spoločná plochá sieť 65 × 65 vrcholov, výška a zmeny sú z textúry 67 × 67
// (výška vo svete, zmena výšky, rozbahnenie, vlhkosť; jeden okraj naviac na každej strane kvôli normále).
shader_type spatial;

#include "res://shaders/ground_common.gdshaderinc"

uniform sampler2D height_map : filter_nearest, repeat_disable;

// Bunka jemnej mriežky (m).
const float CELL = 0.0625;

varying vec3 v_world;
varying vec2 v_change;

void vertex() {
    // Vrchol (i, j) je v textúre na (i + 1, j + 1).
    ivec2 t = ivec2(floor(VERTEX.xz / CELL + 0.5)) + ivec2(1);
    vec4 centre = texelFetch(height_map, t, 0);
    float west = texelFetch(height_map, t + ivec2(-1, 0), 0).x;
    float east = texelFetch(height_map, t + ivec2(1, 0), 0).x;
    float north = texelFetch(height_map, t + ivec2(0, -1), 0).x;
    float south = texelFetch(height_map, t + ivec2(0, 1), 0).x;
    VERTEX.y = centre.x;
    NORMAL = normalize(vec3(west - east, 2.0 * CELL, north - south));
    v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    v_change = centre.yz;
}

void fragment() {
    vec3 world_normal = normalize((INV_VIEW_MATRIX * vec4(NORMAL, 0.0)).xyz);
    vec3 albedo;
    float roughness;
    float specular;
    vec3 normal;
    ground_look(v_world, world_normal, v_change.x, v_change.y, albedo, roughness, specular, normal);
    ALBEDO = albedo;
    ROUGHNESS = roughness;
    SPECULAR = specular;
    NORMAL = normalize((VIEW_MATRIX * vec4(normal, 0.0)).xyz);
}
