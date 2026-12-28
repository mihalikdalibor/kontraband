// Hmla v pásoch: hustota objemovej hmly v kváderi (FogVolume) z 3D šumu. Šum je vo svete a posúva ho vietor (wind_travel),
// takže pásy putujú s poryvmi. Hustota mizne nad zemou (ground), pri okraji kvádra a pri kamere do 8 m, aby zem pred
// autom ostala čitateľná. wind_travel je globálna uniforma z wind.gdshaderinc (deklarácia je tu, lebo fog shader
// nepotrebuje ostatné funkcie vetra).
shader_type fog;

global uniform vec2 wind_travel;

// 3D šum (bezšvový), nastavuje FogPatches.
uniform sampler3D patch_noise : repeat_enable;
// Výška zeme pod autom (m vo svete) a poloha kamery vo svete; posiela FogPatches každý snímok.
uniform float ground = 0.0;
uniform vec3 viewer = vec3(0.0);

// Najväčšia hustota pásov (fog.patches z look.json, posiela FogPatches) a perióda šumu (m) v smere x, y a z; hustota
// prahuje šum od 0.5 do 0.8.
uniform float patch_density = 1.0;
const vec3 NOISE_PERIOD = vec3(48.0, 24.0, 48.0);
// Hustota je plná do 3 m nad zemou, nulová nad 9 m; pri okraji kvádra mizne na 10 m a pri kamere je nulová do 8 m (plná od 18 m).
const float HEIGHT_FULL = 3.0;
const float HEIGHT_NONE = 9.0;
const float EDGE_FADE = 10.0;
const float VIEWER_NONE = 8.0;
const float VIEWER_FULL = 18.0;
// Farba rozptylu hmly; rovnaká ako VolumetricAlbedo v SceneLook (predvolená farba fog shadera je čierna, pásy by stmavli).
const vec3 FOG_ALBEDO = vec3(0.9, 0.93, 0.95);

void fog() {
    vec3 p = (WORLD_POSITION - vec3(wind_travel.x, 0.0, wind_travel.y)) / NOISE_PERIOD;
    float patch = smoothstep(0.5, 0.8, texture(patch_noise, p).r);
    float height = 1.0 - smoothstep(HEIGHT_FULL, HEIGHT_NONE, WORLD_POSITION.y - ground);
    vec3 edge = min(UVW, 1.0 - UVW) * SIZE;
    float inside = smoothstep(0.0, EDGE_FADE, min(edge.x, edge.z));
    float away = smoothstep(VIEWER_NONE, VIEWER_FULL, distance(WORLD_POSITION, viewer));
    ALBEDO = FOG_ALBEDO;
    DENSITY = patch_density * patch * height * inside * away;
}
