// Tráva: trsy stebiel zo siete z kódu (GrassField). Trs má tri vrstvy (COLOR.g): vysoké ohnuté steblá (0), nízky koberec okolo
// koreňa (0.5) a tenké suché steblá (1). Údaje trsu prichádzajú v INSTANCE_CUSTOM: x škvrna farby (0 zelená, 0.5 olivová,
// 1 suchá), y podiel trávnatej zeme pod trsom, z príznaky vrstiev (1 suché steblá, 2 ležiaci trs, iba vysoké steblá) a w výška
// vysokých stebiel. Farba ide od koreňa, ktorý nadväzuje na farbu zeme, cez telo steblá po svetlejšiu špičku. Vietor ohýba
// špičku, trs sa na konci dohľadu zmenšuje na nulu. Tiene nevrhá, prijíma ich.
shader_type spatial;
render_mode cull_disabled;

#include "res://shaders/wind.gdshaderinc"

// Vzdialenosť (m), v ktorej trs zmizne; posledných 20 % sa zmenšuje. Nastavuje GrassField z grass.distance.
uniform float fade_distance = 45.0;
// To isté pre koberec a suché steblá, ktoré sa ďaleko nekreslia.
uniform float skirt_fade = 30.0;
uniform float straw_fade = 18.0;
// Koreň nad trávnatou zemou a nad lístím alebo cestou (tmavšie než zem, aby trs nesvietil ako nálepka na jej farbe).
uniform vec3 turf_root_colour : source_color = vec3(0.30, 0.31, 0.15);
uniform vec3 litter_root_colour : source_color = vec3(0.27, 0.20, 0.13);
// Telo steblá podľa škvrny farby (0 zelená, 0.5 olivová, 1 suchá) a farba suchej špičky a stebliny.
uniform vec3 green_colour : source_color = vec3(0.30, 0.38, 0.15);
uniform vec3 olive_colour : source_color = vec3(0.36, 0.37, 0.17);
uniform vec3 dry_colour : source_color = vec3(0.52, 0.45, 0.25);
uniform vec3 straw_colour : source_color = vec3(0.62, 0.55, 0.34);
// Najväčší výkyv špičky vo vetre (m).
uniform float wind_strength = 0.04;

varying float v_height;
varying float v_blade;
varying float v_hue;
varying float v_turf;
varying float v_tuft;
varying float v_layer;
varying float v_push;

void vertex() {
    vec3 origin = MODEL_MATRIX[3].xyz;
    float dist = distance(origin, CAMERA_POSITION_WORLD);
    float fade = 1.0 - smoothstep(0.8 * fade_distance, fade_distance, dist);
    v_height = UV.y;
    v_blade = COLOR.r;
    v_layer = COLOR.g;
    v_hue = INSTANCE_CUSTOM.x;
    v_turf = INSTANCE_CUSTOM.y;
    // Náhodné číslo trsu z jeho polohy.
    v_tuft = fract(origin.x * 12.9898 + origin.z * 78.233);
    // Tlak vetra v mieste trsu: poryv sa z neho prenesie do farby (fragment), takže pás svetla ide po lúke.
    v_push = wind_push(origin.xz);

    // Vrstvy: vysoké steblá majú výšku trsu, koberec a suché steblá majú vlastný dohľad; ležiaci trs má iba vysoké steblá
    // a suché steblá iba trsy, ktoré ich majú. Vypnutá vrstva sa zmenší k počiatku trsu.
    bool lying = INSTANCE_CUSTOM.z > 1.5;
    bool has_straw = mod(INSTANCE_CUSTOM.z, 2.0) > 0.5;
    float sway_factor = 1.0;
    if (v_layer < 0.25) {
        VERTEX.y *= INSTANCE_CUSTOM.w;
    } else if (v_layer < 0.75) {
        fade *= lying ? 0.0 : 1.0 - smoothstep(0.8 * skirt_fade, skirt_fade, dist);
        sway_factor = 0.0;
    } else {
        fade *= (has_straw && !lying) ? 1.0 - smoothstep(0.8 * straw_fade, straw_fade, dist) : 0.0;
        sway_factor = 1.3;
    }

    // Zmenšenie k počiatku trsu, čo je koreň.
    VERTEX *= fade;

    // Vietor: výkyv vo svete rastie so štvorcom výšky steblá a s tlakom vetra v mieste trsu (wind.gdshaderinc); do osí trsu
    // sa prepočíta späť. Koberec sa nehýbe (výkyv by bol pár centimetrov), vysoká steblina sa hýbe viac. Vypnuté vrstvy a korene vietor nepotrebujú.
    if (fade > 0.0 && sway_factor > 0.0 && UV.y > 0.0) {
        vec2 sway_xz = wind_sway(origin.xz, wind_strength * sway_factor, 2.6);
        vec3 sway = vec3(sway_xz.x, 0.0, sway_xz.y) * UV.y * UV.y * fade;
        mat3 basis = mat3(MODEL_MATRIX);
        vec3 axis_scale = vec3(dot(basis[0], basis[0]), dot(basis[1], basis[1]), dot(basis[2], basis[2]));
        VERTEX += (transpose(basis) * sway) / max(axis_scale, vec3(1e-4));
    }
}

void fragment() {
    // Pri MSAA sa varying môže vyextrapolovať mimo trojuholníka; záporný základ pow by dal NaN a čierny bod.
    float along = clamp(v_height, 0.0, 1.0);
    float blade = fract(v_blade * 5.3 + v_tuft);

    vec3 body = mix(green_colour, olive_colour, smoothstep(0.0, 0.5, v_hue));
    body = mix(body, dry_colour, smoothstep(0.45, 1.0, v_hue));
    vec3 tip_colour = mix(body, dry_colour, 0.25 + 0.5 * blade);
    float tip_share = smoothstep(0.45, 1.0, along);
    vec3 root = mix(litter_root_colour, turf_root_colour, v_turf);

    vec3 colour;
    if (v_layer > 0.75) {
        // Steblina: slamová, od koreňa sa pomaly rozjasní.
        colour = mix(root, straw_colour, pow(along, 0.55)) * mix(0.85, 1.15, blade);
    } else {
        float root_reach = v_layer > 0.25 ? 0.9 : 0.6;
        colour = mix(root, mix(body, tip_colour, tip_share), pow(along, root_reach)) * mix(0.82, 1.16, blade);
    }
    // Ohnuté steblá ukazujú oblohe svetlejšiu stranu: nad poryvom (tlak nad 1) sa farba nad koreňom rozjasní, pod tichom stmavne.
    colour *= 1.0 + 0.25 * clamp(v_push - 1.0, -1.0, 2.0) * along;

    ALBEDO = colour;
    ROUGHNESS = 0.75;
    SPECULAR = 0.25;
    BACKLIGHT = colour * 0.3;
    // Stebla sú dvojstranné; zadná strana nesmie mať normálu dolu, preto sa vráti normála zo siete (naklonená nahor).
    if (!FRONT_FACING) {
        NORMAL = -NORMAL;
    }
}
