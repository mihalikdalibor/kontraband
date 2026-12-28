// Spoločný vzhľad zeme podľa polohy vo svete. Používa ho pôvodná sieť (ground.gdshader) aj jemné bloky
// (ground_chunk.gdshader), takže na hranici bloku sa farba ani lesk nezmenia.
// Zem je zmes piatich materiálov (tráva, lístie, cesta, blato, asfalt) podľa mapy zmesi; váhy sa spájajú podľa výšky
// materiálu, takže lístie končí po kúskoch a nie plynulým prelievaním. Mokro, čerstvé blato a mláky dopĺňa vlhkosť a zmena zeme z jadra.

// Farba pevného povrchu z mapy 401 × 401 (jeden pixel na vrchol mriežky); mäkké materiály majú vlastnú farbu.
uniform sampler2D colour_map : source_color, filter_linear_mipmap, repeat_disable;
// Zmes povrchov: r = tráva, g = lístie, b = cesta, a = blato; zvyšok do 1 je pevný povrch.
uniform sampler2D mix_map : filter_linear_mipmap, repeat_disable;
// Druhá mapa: r = vlhkosť (0 až 1), g = mäkká zem (1) alebo pevný povrch (0).
uniform sampler2D soil_map : filter_linear_mipmap, repeat_disable;
// Normála pôvodnej siete (x, z; y sa dopočíta), aby jemný blok na okraji sedel s pôvodnou sieťou.
uniform sampler2D base_normal_map : filter_linear, repeat_disable;
// Šum 0 až 1 (r = g = b). Opakuje sa.
uniform sampler2D detail_map : filter_linear_mipmap_anisotropic, repeat_enable;

// Materiály: _ah = albedo (sRGB) a výška (alfa, lineárne), _nr = normála (r, g; OpenGL) a drsnosť (b), všetko lineárne.
uniform sampler2D grass_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D grass_nr : filter_linear_mipmap, repeat_enable;
uniform sampler2D litter_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D litter_nr : filter_linear_mipmap, repeat_enable;
uniform sampler2D road_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D road_nr : filter_linear_mipmap, repeat_enable;
uniform sampler2D mud_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D mud_nr : filter_linear_mipmap, repeat_enable;
uniform sampler2D asphalt_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D asphalt_nr : filter_linear_mipmap, repeat_enable;

uniform vec2 map_origin = vec2(-200.0);
uniform float map_size = 401.0;
// Drsnosť suchého povrchu; klzká plocha je lesklejšia (drsnosť materiálov sa o tento pomer upraví).
uniform float base_roughness = 0.95;

// Perióda textúry šumu vo svete (m): hrubý šum má útvary asi 1.5 m.
const float COARSE_PERIOD = 23.0;

// Perióda opakovania materiálu vo svete (m).
const float GRASS_PERIOD = 2.5;
const float LITTER_PERIOD = 2.5;
const float ROAD_PERIOD = 3.0;
const float MUD_PERIOD = 2.0;
const float ASPHALT_PERIOD = 3.0;
// Proti opakovaniu sa každý materiál číta aj otočený a v 3.7-krát väčšej mierke; mieša sa podľa hrubého šumu.
const mat2 TILE_TURN = mat2(vec2(0.6, 0.8), vec2(-0.8, 0.6));
const float TILE_LARGE = 3.7;
// Veľká otočená mierka sa vo vzdialenosti od FAR_TILING_START do FAR_TILING_END (m) vytráca.
const float FAR_TILING_START = 25.0;
const float FAR_TILING_END = 50.0;

// Materiál s menšou váhou sa nečíta. Výška materiálu pridáva k váhe HEIGHT_BIAS; podiel nad najvyššou o BLEND_DEPTH menej sa zahodí.
const float ACTIVE_WEIGHT = 0.01;
const float USED_WEIGHT = 0.02;
const float HEIGHT_BIAS = 0.35;
const float BLEND_DEPTH = 0.2;

// Sila normál materiálov (1 = podľa textúry).
const float GRASS_BUMP = 0.8;
const float LITTER_BUMP = 1.0;
const float ROAD_BUMP = 1.0;
const float MUD_BUMP = 0.45;
const float ASPHALT_BUMP = 1.0;

// Farebné doladenie materiálov (násobok lineárneho albedo): tráva zelenšia, lístie tlmenejšie, cesta a blato teplejšie hnedé.
const vec3 GRASS_TINT = vec3(0.78, 0.95, 0.72);
const vec3 LITTER_TINT = vec3(0.95, 0.92, 0.90);
const vec3 ROAD_TINT = vec3(1.08, 1.0, 0.88);
const vec3 MUD_TINT = vec3(1.65, 1.2, 0.85);

// Priemerné albedo asfaltu (lineárne): farba z colour_map ho preskupí na asfalt, betón alebo klzkú plochu.
const vec3 ASPHALT_REFERENCE = vec3(0.074, 0.074, 0.065);
// Voda v mláke: tmavohnedé albedo (lineárne).
const vec3 PUDDLE_ALBEDO = vec3(0.035, 0.024, 0.016);
// Násobok farby vlhkej zeme na okraji blata (lineárne): zem sa len stmavne, textúra ostane, bez svetlého odrazu oblohy.
const vec3 DAMP_SOIL_TINT = vec3(0.60, 0.54, 0.48);
// Sila hrubého šumu pri hranici blata (0 až 1): obrys sa tak nezdá rovný.
const float MUD_BORDER_NOISE = 0.3;

// Čítanie albedo a výšky materiálu: pri váhe blendu 0 iba normálna mierka, pri 1 iba veľká otočená, medzi nimi obe.
// Derivácie sa dodávajú, lebo čítanie je vo vetve (textureGrad nepotrebuje súvislé derivácie).
vec4 tap_albedo(sampler2D tex, vec2 p, vec2 dx, vec2 dy, float period, float blend) {
    float near_scale = 1.0 / period;
    float far_scale = near_scale / TILE_LARGE;
    if (blend < 0.02) {
        return textureGrad(tex, p * near_scale, dx * near_scale, dy * near_scale);
    }
    vec4 far_tap = textureGrad(tex, TILE_TURN * p * far_scale, TILE_TURN * dx * far_scale, TILE_TURN * dy * far_scale);
    if (blend > 0.98) {
        return far_tap;
    }
    return mix(textureGrad(tex, p * near_scale, dx * near_scale, dy * near_scale), far_tap, blend);
}

// Vodorovná zmena normály (x, z) a drsnosť: normála OpenGL, zelená smeruje k hornému okraju obrázka, teda k −z.
// Normála sa číta iba v jednej mierke (opakovanie skrýva zmena sily podľa hrubého šumu a albedo).
vec3 tap_normal(sampler2D tex, vec2 p, vec2 dx, vec2 dy, float period) {
    float near_scale = 1.0 / period;
    vec3 t = textureGrad(tex, p * near_scale, dx * near_scale, dy * near_scale).rgb;
    return vec3(t.r * 2.0 - 1.0, 1.0 - t.g * 2.0, t.b);
}

// Normála pôvodnej siete vo svete.
vec3 ground_base_normal(vec2 world_xz) {
    vec2 uv = (world_xz - map_origin + 0.5) / map_size;
    vec2 xz = texture(base_normal_map, uv).rg;
    return vec3(xz.x, sqrt(max(1.0 - dot(xz, xz), 0.0001)), xz.y);
}

// albedo, roughness a normal_out (vo svete) z polohy, vzdialenosti od kamery (m), normály (vo svete), zmeny výšky a rozbahnenia.
void ground_look(
        vec3 world, float view_distance, vec3 normal_in, float dh, float kneading,
        out vec3 albedo, out float roughness, out float specular, out vec3 normal_out) {
    vec2 uv = (world.xz - map_origin + 0.5) / map_size;
    vec2 soil = texture(soil_map, uv).rg;
    vec4 mixed = texture(mix_map, uv);
    float moisture = soil.r;
    float soft = soil.g;

    vec4 coarse = texture(detail_map, world.xz / COARSE_PERIOD);
    vec2 dx = dFdx(world.xz);
    vec2 dy = dFdy(world.xz);
    vec2 uv_dx = dx / map_size;
    vec2 uv_dy = dy / map_size;

    // Okraj blata: vlhkosť z mapy vedie rovnou čiarou cez cestu, kým váha blata (mixed.a) je so šumom nepravidelná.
    // Mokro a mláky preto násobí faktor z váhy blata; pri blate je 1 a pri okraji blata sa znižuje. Ďalej od blata (mokré
    // koľaje mimo blatovej jamy) je faktor 1, takže sa tam nič nemení.
    const float MUD_REACH = 1.0;
    float reach = MUD_REACH / map_size;
    float mud_near = max(max(texture(mix_map, uv + vec2(reach, 0.0)).a, texture(mix_map, uv - vec2(reach, 0.0)).a),
            max(max(texture(mix_map, uv + vec2(0.0, reach)).a, texture(mix_map, uv - vec2(0.0, reach)).a), mixed.a));
    float mud_zone = smoothstep(0.03, 0.15, mud_near);
    float mud_edge = smoothstep(0.15, 0.45, mixed.a + 0.35 * (coarse.b - 0.5));
    float wet_factor = mix(1.0, mud_edge, mud_zone);

    // Mokrá zem je tmavšia a lesklejšia. Zmena výšky o 1 cm alebo rozbahnenie 0.25 sa ešte neprejaví;
    // suchá zem dostane skôr tmavšiu stopu než hnedú čiaru.
    float wet = soft * smoothstep(0.55, 0.8, moisture) * wet_factor;
    float churn = max(smoothstep(0.25, 0.7, kneading), smoothstep(0.01, 0.04, abs(dh)));
    float fresh = soft * churn * mix(0.15, 1.0, smoothstep(0.15, 0.45, moisture));

    // Hranica blata: hrubý šum (útvary asi 1.5 m) posúva váhu blata iba pri okraji (kde je váha medzi 0 a 1),
    // takže obrys nemá rovné strany. Vnútri blata a mimo neho sa nemení.
    float border = 4.0 * mixed.a * (1.0 - mixed.a);
    float mud = clamp(mixed.a + MUD_BORDER_NOISE * border * (coarse.b - 0.5), 0.0, 1.0);

    // Váhy materiálov: čerstvé blato zoslabí ostatné mäkké povrchy; pevný povrch je to, čo v mape zmesi chýba do 1.
    float w_grass = mixed.r * (1.0 - fresh);
    float w_litter = mixed.g * (1.0 - fresh);
    float w_road = mixed.b * (1.0 - fresh);
    float w_mud = mix(mud, 1.0, fresh);
    float w_asphalt = clamp((1.0 - (mixed.r + mixed.g + mixed.b + mud) - 0.03) / 0.97, 0.0, 1.0);

    // Každý materiál má vlastný prah hrubého šumu, aby sa opakovanie nekrylo.
    // Druhá (veľká otočená) mierka sa ďaleko nečíta: tam textúra splynie do priemeru.
    float n = coarse.b;
    float near_only = smoothstep(FAR_TILING_START, FAR_TILING_END, view_distance);
    float blend_grass = smoothstep(0.30, 0.70, n) * (1.0 - near_only);
    float blend_litter = smoothstep(0.36, 0.76, n) * (1.0 - near_only);
    float blend_road = smoothstep(0.25, 0.65, n) * (1.0 - near_only);
    float blend_mud = smoothstep(0.40, 0.80, n) * (1.0 - near_only);
    float blend_asphalt = smoothstep(0.20, 0.60, n) * (1.0 - near_only);

    // Najprv albedo a výška aktívnych materiálov, podľa nich sa upravia váhy.
    vec4 ah_grass = vec4(0.0);
    vec4 ah_litter = vec4(0.0);
    vec4 ah_road = vec4(0.0);
    vec4 ah_mud = vec4(0.0);
    vec4 ah_asphalt = vec4(0.0);
    float a_grass = -1.0;
    float a_litter = -1.0;
    float a_road = -1.0;
    float a_mud = -1.0;
    float a_asphalt = -1.0;
    if (w_grass > ACTIVE_WEIGHT) {
        ah_grass = tap_albedo(grass_ah, world.xz, dx, dy, GRASS_PERIOD, blend_grass);
        ah_grass.rgb *= GRASS_TINT;
        a_grass = w_grass + HEIGHT_BIAS * ah_grass.a;
    }
    if (w_litter > ACTIVE_WEIGHT) {
        ah_litter = tap_albedo(litter_ah, world.xz, dx, dy, LITTER_PERIOD, blend_litter);
        ah_litter.rgb *= LITTER_TINT;
        a_litter = w_litter + HEIGHT_BIAS * ah_litter.a;
    }
    if (w_road > ACTIVE_WEIGHT) {
        ah_road = tap_albedo(road_ah, world.xz, dx, dy, ROAD_PERIOD, blend_road);
        ah_road.rgb *= ROAD_TINT;
        a_road = w_road + HEIGHT_BIAS * ah_road.a;
    }
    if (w_mud > ACTIVE_WEIGHT) {
        ah_mud = tap_albedo(mud_ah, world.xz, dx, dy, MUD_PERIOD, blend_mud);
        ah_mud.rgb *= MUD_TINT;
        a_mud = w_mud + HEIGHT_BIAS * ah_mud.a;
    }
    if (w_asphalt > ACTIVE_WEIGHT) {
        ah_asphalt = tap_albedo(asphalt_ah, world.xz, dx, dy, ASPHALT_PERIOD, blend_asphalt);
        ah_asphalt.rgb *= textureGrad(colour_map, uv, uv_dx, uv_dy).rgb / ASPHALT_REFERENCE;
        a_asphalt = w_asphalt + HEIGHT_BIAS * ah_asphalt.a;
    }

    float top = max(max(max(a_grass, a_litter), max(a_road, a_mud)), a_asphalt);
    float b_grass = max(a_grass - top + BLEND_DEPTH, 0.0);
    float b_litter = max(a_litter - top + BLEND_DEPTH, 0.0);
    float b_road = max(a_road - top + BLEND_DEPTH, 0.0);
    float b_mud = max(a_mud - top + BLEND_DEPTH, 0.0);
    float b_asphalt = max(a_asphalt - top + BLEND_DEPTH, 0.0);
    float inverse_sum = 1.0 / (b_grass + b_litter + b_road + b_mud + b_asphalt);
    b_grass *= inverse_sum;
    b_litter *= inverse_sum;
    b_road *= inverse_sum;
    b_mud *= inverse_sum;
    b_asphalt *= inverse_sum;

    vec3 colour = ah_grass.rgb * b_grass + ah_litter.rgb * b_litter + ah_road.rgb * b_road
            + ah_mud.rgb * b_mud + ah_asphalt.rgb * b_asphalt;
    float material_height = ah_grass.a * b_grass + ah_litter.a * b_litter + ah_road.a * b_road
            + ah_mud.a * b_mud + ah_asphalt.a * b_asphalt;

    // Normála a drsnosť sa čítajú iba z materiálov, ktoré v mieste niečo znamenajú.
    float mud_rough = mix(0.6, 0.2, smoothstep(0.3, 0.8, moisture));
    vec2 bump = vec2(0.0);
    float rough = 0.0;
    float used = 0.0;
    if (b_grass > USED_WEIGHT) {
        vec3 t = tap_normal(grass_nr, world.xz, dx, dy, GRASS_PERIOD);
        bump += b_grass * GRASS_BUMP * t.xy;
        rough += b_grass * t.z;
        used += b_grass;
    }
    if (b_litter > USED_WEIGHT) {
        vec3 t = tap_normal(litter_nr, world.xz, dx, dy, LITTER_PERIOD);
        bump += b_litter * LITTER_BUMP * t.xy;
        rough += b_litter * t.z;
        used += b_litter;
    }
    if (b_road > USED_WEIGHT) {
        vec3 t = tap_normal(road_nr, world.xz, dx, dy, ROAD_PERIOD);
        bump += b_road * ROAD_BUMP * t.xy;
        rough += b_road * t.z;
        used += b_road;
    }
    if (b_mud > USED_WEIGHT) {
        vec3 t = tap_normal(mud_nr, world.xz, dx, dy, MUD_PERIOD);
        bump += b_mud * MUD_BUMP * t.xy;
        rough += b_mud * (mud_rough + (t.z - 0.52) * 0.5);
        used += b_mud;
    }
    if (b_asphalt > USED_WEIGHT) {
        vec3 t = tap_normal(asphalt_nr, world.xz, dx, dy, ASPHALT_PERIOD);
        bump += b_asphalt * ASPHALT_BUMP * t.xy;
        rough += b_asphalt * t.z;
        used += b_asphalt;
    }
    bump /= used;
    rough /= used;

    // Rozbahnený a mokrý povrch je hladší (jemný šum na lesklom povrchu by iskril); sila sa mení podľa hrubého šumu, aby sa vzor nezdal opakovaný.
    bump *= mix(1.0, 0.6, fresh) * mix(1.0, 0.5, wet) * (0.75 + 0.5 * smoothstep(0.3, 0.7, n));

    // Prechod okrajom blata (váha blata asi 0.03 až 0.6): zem sa len stmavne na vlhkú a textúra ostane, nie je svetlá sivá
    // z pevného povrchu ani z odrazu oblohy; odraz oblohy patrí iba mláke.
    float rim = smoothstep(0.03, 0.1, mud) * (1.0 - smoothstep(0.5, 0.6, mud));
    colour *= mix(vec3(1.0), DAMP_SOIL_TINT, rim);

    colour *= mix(1.0, 0.55, wet);
    colour *= 1.0 + 0.25 * (coarse.b - 0.5);
    colour *= 1.0 - 0.25 * churn * soft;

    roughness = rough * (base_roughness / 0.95);
    roughness = min(roughness, mix(roughness, 0.35, wet));
    // Vlhká zem je len o trochu hladšia než suchá.
    roughness = mix(roughness, roughness * 0.85, rim);
    // Lesk mokrej zeme odráža iba tlmenú oblohu; pri šikmom pohľade by odraz oblohy blato zošedol, preto slabší odraz mimo mlák.
    specular = mix(0.5, 0.18, max(wet, fresh));
    specular = mix(specular, 0.18, rim);

    normal_out = normalize(vec3(normal_in.x + bump.x, normal_in.y, normal_in.z + bump.y));

    // Mláka: mokrá zem v hlbokej koľaji alebo v spodných 45 % blatového úseku; okraj ide podľa výšky materiálu
    // a ďaleko, kde sa výška materiálu pri zmenšení strieda z pixelu na pixel, je mäkší, aby okraj nemihal.
    float level = max(smoothstep(0.03, 0.06, -dh), 0.45 * smoothstep(0.6, 0.85, mixed.a));
    float edge_width = max(0.08, 2.0 * fwidth(material_height));
    float puddle = soft * smoothstep(0.70, 0.74, moisture) * clamp((level - material_height) / edge_width, 0.0, 1.0) * wet_factor;
    colour = mix(colour, PUDDLE_ALBEDO, puddle);
    roughness = mix(roughness, 0.06, puddle);
    specular = mix(specular, 0.5, puddle);
    normal_out = normalize(mix(normal_out, vec3(0.0, 1.0, 0.0), puddle));

    // Geometrické antialiasing lesku: rozptyl normály na pixeli zväčší drsnosť, inak by lesk na hranách koľají blikal.
    // Ploché mláky majú normálu takmer konštantnú, takže si zachovajú odraz oblohy.
    vec3 normal_dx = dFdx(normal_out);
    vec3 normal_dy = dFdy(normal_out);
    float variance = 0.25 * (dot(normal_dx, normal_dx) + dot(normal_dy, normal_dy));
    roughness = sqrt(roughness * roughness + min(2.0 * variance, 0.18));

    albedo = colour;
}
