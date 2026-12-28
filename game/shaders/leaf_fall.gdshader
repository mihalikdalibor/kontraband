// Padajúce lístie v lese: list sa rodí v kvádri okolo stredu (centre, extents) a vietor ho nesie podľa rýchlosti vetra v mieste
// listu (wind_speed_at). Rýchlosť sa k cieľu blíži s časovou konštantou 0.4 s a pomaly kolíše. Vodorovne sa poloha balí do
// kvádra a na jeho okraji sa list zmenšuje na nulu, takže prebalenie nevidno. Zvisle sa nebalí. List sa otáča okolo vlastnej
// náhodnej osi. Uzol lístia je v počiatku, polohy sú vo svete; pohyb počíta tento shader (disable_velocity), motor ho nepridáva.
// CUSTOM: x kľúč listu (náhodné číslo), y vek (s), zvyšok sa nepoužíva. COLOR: odtieň listu z kľúča (okrová až červenohnedá).
// Používa ho FallingLeaves.
shader_type particles;
render_mode disable_velocity;

#include "res://shaders/wind.gdshaderinc"

// Stred a polovičné rozmery kvádra vo svete (m); FallingLeaves ich posiela každú snímku.
uniform vec3 centre;
uniform vec3 extents;

// Pád (m/s), rýchlosť listu vo vetre sa berie ako podiel vetra, časová konštanta (s), najväčšie kolísanie (m/s) vodorovne a zvisle.
const float FALL_SPEED = 0.6;
const float WIND_SHARE = 0.7;
const float RESPONSE_TIME = 0.4;
const float SWAY_HORIZONTAL = 0.35;
const float SWAY_VERTICAL = 0.15;
// Pásmo pri okraji kvádra (m), v ktorom sa list zmenšuje na nulu.
const float EDGE_BAND = 3.0;
// Farby listu (lineárne): okrová, hnedá a červenohnedá.
const vec3 LEAF_OCHRE = vec3(0.62, 0.42, 0.15);
const vec3 LEAF_BROWN = vec3(0.42, 0.26, 0.11);
const vec3 LEAF_RED_BROWN = vec3(0.40, 0.17, 0.09);
// Rozsah otáčania (°/s) a veľkosti listu.
const float SPIN_MIN = 60.0;
const float SPIN_MAX = 180.0;
const float SIZE_MIN = 0.7;
const float SIZE_MAX = 1.3;

// Pseudonáhodné číslo od 0 do 1 (lineárny kongruentný generátor); stav sa posunie.
float next_random(inout uint state) {
    state = state * 1664525u + 1013904223u;
    return float(state >> 8u) / 16777216.0;
}

// Rotácia okolo osi (Rodriguesov vzorec), stĺpce sú osi siete listu vo svete.
mat3 spin_matrix(vec3 axis, float angle) {
    float c = cos(angle);
    float s = sin(angle);
    float t = 1.0 - c;
    return mat3(
            vec3(t * axis.x * axis.x + c, t * axis.x * axis.y + s * axis.z, t * axis.x * axis.z - s * axis.y),
            vec3(t * axis.x * axis.y - s * axis.z, t * axis.y * axis.y + c, t * axis.y * axis.z + s * axis.x),
            vec3(t * axis.x * axis.z + s * axis.y, t * axis.y * axis.z - s * axis.x, t * axis.z * axis.z + c));
}

void start() {
    uint state = RANDOM_SEED + INDEX * 9781u + NUMBER * 6271u;
    float key = next_random(state);
    float rx = next_random(state);
    float ry = next_random(state);
    float rz = next_random(state);
    float keep = next_random(state);
    // Pod pomerom vysielania (AMOUNT_RATIO z amount_ratio) list nevznikne, takže pri tichu padá menej lístia.
    if (keep > AMOUNT_RATIO) {
        ACTIVE = false;
    }

    TRANSFORM = mat4(1.0);
    TRANSFORM[3].xyz = centre + (vec3(rx, ry, rz) * 2.0 - 1.0) * extents;
    CUSTOM = vec4(key, 0.0, 0.0, 0.0);
    // Odtieň podľa kľúča: od okrovej po hnedú (prvá polovica) a od hnedej po červenohnedú (druhá polovica).
    vec3 tint = key < 0.5 ? mix(LEAF_OCHRE, LEAF_BROWN, key * 2.0) : mix(LEAF_BROWN, LEAF_RED_BROWN, (key - 0.5) * 2.0);
    COLOR = vec4(tint, 1.0);
    VELOCITY = vec3(0.0, -FALL_SPEED, 0.0);
}

void process() {
    // Vlastnosti listu sa odvodia z jeho kľúča, takže nie je treba ukladať ich do CUSTOM.
    uint state = uint(CUSTOM.x * 16777216.0);
    next_random(state);
    next_random(state);
    float ax = next_random(state);
    float ay = next_random(state);
    float az = next_random(state);
    float spin = mix(SPIN_MIN, SPIN_MAX, next_random(state)) * PI / 180.0;
    float size = mix(SIZE_MIN, SIZE_MAX, next_random(state));
    float phase_x = next_random(state) * TAU;
    float phase_z = next_random(state) * TAU;
    float phase_y = next_random(state) * TAU;
    vec3 axis_raw = vec3(ax, ay, az) - 0.5;
    vec3 axis = length(axis_raw) > 0.001 ? normalize(axis_raw) : vec3(0.0, 1.0, 0.0);

    // Vietor v mieste listu: smer celého vetra (vodorovne) vynásobený jeho silou v mieste.
    vec2 blow_dir = wind_vector / max(length(wind_vector), 0.001);
    vec2 blow = blow_dir * wind_speed_at(TRANSFORM[3].xz);
    float t = TIME;
    vec3 sway = vec3(
            SWAY_HORIZONTAL * sin(t * 1.3 + phase_x),
            SWAY_VERTICAL * sin(t * 1.9 + phase_y),
            SWAY_HORIZONTAL * cos(t * 1.1 + phase_z));
    vec3 target = vec3(blow.x * WIND_SHARE, -FALL_SPEED, blow.y * WIND_SHARE) + sway;

    VELOCITY += (target - VELOCITY) * (1.0 - exp(-DELTA / RESPONSE_TIME));
    TRANSFORM[3].xyz += VELOCITY * DELTA;

    // Vodorovné balenie do kvádra okolo stredu; list na okraji je nulový, takže skok nie je vidieť.
    vec3 rel = TRANSFORM[3].xyz - centre;
    rel.xz = mod(rel.xz + extents.xz, 2.0 * extents.xz) - extents.xz;
    TRANSFORM[3].xz = centre.xz + rel.xz;
    float edge = min(extents.x - abs(rel.x), extents.z - abs(rel.z));
    float shrink = clamp(edge / EDGE_BAND, 0.0, 1.0);

    // Otáčanie okolo vlastnej osi podľa veku a veľkosť s pádom k okraju.
    CUSTOM.y += DELTA;
    mat3 turn = spin_matrix(axis, spin * CUSTOM.y) * (size * shrink);
    TRANSFORM = mat4(
            vec4(turn[0], 0.0),
            vec4(turn[1], 0.0),
            vec4(turn[2], 0.0),
            vec4(TRANSFORM[3].xyz, 1.0));
}
