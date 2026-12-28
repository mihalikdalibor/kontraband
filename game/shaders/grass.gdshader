// Tráva: trsy stebiel zo siete z kódu (GrassField). Farba ide od tmavého koreňa po špičku, špička je suchá žltohnedá až tlmená
// zelená podľa trsu a stebla; vietor ohýba špičku, trs sa na konci dohľadu zmenšuje na nulu. Tiene nevrhá, prijíma ich.
shader_type spatial;
render_mode cull_disabled;

// Vzdialenosť (m), v ktorej trs zmizne; posledných 20 % sa zmenšuje. Nastavuje GrassField z grass.distance.
uniform float fade_distance = 45.0;
uniform vec3 root_colour : source_color = vec3(0.07, 0.08, 0.035);
uniform vec3 dry_colour : source_color = vec3(0.52, 0.45, 0.25);
uniform vec3 green_colour : source_color = vec3(0.31, 0.38, 0.16);
// Najväčší výkyv špičky vo vetre (m).
uniform float wind_strength = 0.04;

varying float v_height;
varying float v_tuft;
varying float v_blade;

float hash12(vec2 p) {
    return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453);
}

void vertex() {
    vec3 origin = MODEL_MATRIX[3].xyz;
    float fade = 1.0 - smoothstep(0.8 * fade_distance, fade_distance, distance(origin, CAMERA_POSITION_WORLD));
    v_height = UV.y;
    v_tuft = hash12(origin.xz);
    v_blade = COLOR.r;

    // Zmenšenie k počiatku trsu, čo je koreň.
    VERTEX *= fade;

    // Vietor: výkyv vo svete rastie so štvorcom výšky steblá, fáza podľa polohy; do osí trsu sa prepočíta späť.
    float phase = dot(origin.xz, vec2(0.35, 0.21));
    vec2 gust = vec2(sin(TIME * 1.7 + phase), cos(TIME * 1.3 + phase * 1.4))
        + 0.35 * vec2(sin(TIME * 3.1 + phase * 2.3), cos(TIME * 2.7 + phase * 1.9));
    vec3 sway = vec3(gust.x, 0.0, gust.y) * wind_strength * UV.y * UV.y * fade;
    mat3 basis = mat3(MODEL_MATRIX);
    vec3 axis_scale = vec3(dot(basis[0], basis[0]), dot(basis[1], basis[1]), dot(basis[2], basis[2]));
    VERTEX += (transpose(basis) * sway) / max(axis_scale, vec3(1e-4));
}

void fragment() {
    float tip_mix = smoothstep(0.15, 0.55, fract(v_tuft * 3.7 + v_blade * 0.45));
    vec3 tip = mix(dry_colour, green_colour, tip_mix);
    float shade = mix(0.82, 1.16, fract(v_blade * 5.3 + v_tuft));
    // Pri MSAA sa varying môže vyextrapolovať mimo trojuholníka; záporný základ pow by dal NaN a čierny bod.
    float along = clamp(v_height, 0.0, 1.0);
    vec3 colour = mix(root_colour, tip, pow(along, 0.65)) * shade;
    ALBEDO = colour;
    ROUGHNESS = 0.75;
    SPECULAR = 0.25;
    BACKLIGHT = colour * 0.3;
    // Stebla sú dvojstranné; zadná strana nesmie mať normálu dolu, preto sa vráti normála zo siete (naklonená nahor).
    if (!FRONT_FACING) {
        NORMAL = -NORMAL;
    }
}
