// Vietor pre trávu, podrast, stromy a lístie. Globálne uniformy vypĺňa Wind z look.json (wind.speed, wind.gust, wind.direction)
// a v project.godot sú zapísané ako shader_globals. Funkcie zrkadlia WindField.cs (SpeedAt, CellValue): ak sa niečo mení tu,
// zmeniť aj tam, inak sa skúška vetra a vzhľad rozídu.

global uniform vec2 wind_vector;
global uniform vec2 wind_travel;
global uniform float wind_gust;

// Veľkosť bunky šumu (m), rovnaká ako WindField.CellSize.
const float WIND_CELL = 18.0;

// Hodnota bunky (cx, cz) od 0 do 1; hash je rovnaký ako CellValue v C#.
// Pevné hodnoty na kontrolu (celé číslo × 65535, rovnaké ako v WindFieldTests): (0,0)=0, (1,0)=29142, (0,1)=42021,
// (17,42)=28564, (-1,-1)=60387, (-3,200)=55283, (255,255)=60387, (256,0)=0.
float wind_cell(int cx, int cz) {
    uint h = uint(cx & 255) * 374761393u + uint(cz & 255) * 668265263u;
    h = (h ^ (h >> 13u)) * 1274126177u;
    return float((h ^ (h >> 16u)) & 65535u) / 65535.0;
}

// Rýchlosť vetra (m/s) v mieste, vrátane poryvu: |vietor| · max(0, 1 + poryv · (2n − 1)), n je bilineárny šum.
float wind_speed_at(vec2 position) {
    vec2 p = (position - wind_travel) / WIND_CELL;
    vec2 cell = floor(p);
    vec2 f = p - cell;
    vec2 u = f * f * (3.0 - 2.0 * f);
    int x = int(cell.x);
    int z = int(cell.y);
    float low = mix(wind_cell(x, z), wind_cell(x + 1, z), u.x);
    float high = mix(wind_cell(x, z + 1), wind_cell(x + 1, z + 1), u.x);
    float noise = mix(low, high, u.y);
    return length(wind_vector) * max(0.0, 1.0 + wind_gust * (2.0 * noise - 1.0));
}

// Tlak vetra na rastlinu bez jednotky: pri 3 m/s je 1, v poryve 4,8 m/s asi 2, pri 15 m/s 5, najviac 6, pri tichu 0.
float wind_push(vec2 position) {
    float u = wind_speed_at(position);
    float p = u * u / 9.0;
    return 6.0 * p / (5.0 + p);
}

// Výkyv vrcholu vo svete (x a z) pre rastlinu na pozícii position. bend je najväčší výkyv (m) a rate rýchlosť chvenia.
vec2 wind_sway(vec2 position, float bend, float rate) {
    float push = wind_push(position);
    vec2 dir = wind_vector / max(length(wind_vector), 0.001);
    vec2 across = vec2(-dir.y, dir.x);
    float phase = dot(position, vec2(0.35, 0.21));
    float along = 0.3 * sin(TIME * rate + phase);
    float side = 0.3 * cos(TIME * 0.8 * rate + 1.4 * phase);
    return bend * push * (dir * (1.0 + along) + across * side);
}
