// Pôvodná sieť zeme (mriežka 1 m). Tam, kde už existuje jemný blok, sa pixel zahodí.
shader_type spatial;

#include "res://shaders/ground_common.gdshaderinc"

// Maska blokov: ChunkColumns × ChunkRows, r = 1 tam, kde je jemný blok. Bez filtra.
uniform sampler2D chunk_mask : filter_nearest, repeat_disable;
uniform float chunk_size = 4.0;
// Pri hranici s blokom, ktorý nie je jemný, sa pôvodná sieť kreslí o toľko metrov ďalej, aby medzi nimi nezostala škára.
uniform float edge_margin = 0.03;

varying vec3 v_world;

bool chunk_masked(vec2 p) {
    ivec2 c = ivec2(floor((p - map_origin) / chunk_size));
    ivec2 size = textureSize(chunk_mask, 0);
    if (c.x < 0 || c.y < 0 || c.x >= size.x || c.y >= size.y) {
        return false;
    }
    return texelFetch(chunk_mask, c, 0).r > 0.5;
}

void vertex() {
    v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
    float m = edge_margin;
    vec2 p = v_world.xz;
    if (chunk_masked(p + vec2(-m, -m)) && chunk_masked(p + vec2(m, -m))
            && chunk_masked(p + vec2(-m, m)) && chunk_masked(p + vec2(m, m))) {
        discard;
    }

    vec3 world_normal = normalize((INV_VIEW_MATRIX * vec4(NORMAL, 0.0)).xyz);
    vec3 albedo;
    float roughness;
    float specular;
    vec3 normal;
    ground_look(v_world, length(VERTEX), world_normal, 0.0, 0.0, albedo, roughness, specular, normal);
    ALBEDO = albedo;
    ROUGHNESS = roughness;
    SPECULAR = specular;
    NORMAL = normalize((VIEW_MATRIX * vec4(normal, 0.0)).xyz);
}
