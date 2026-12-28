// Špina na aute. Vkladá sa do car_paint.gdshader za funkcie šumu (používa noise_grad). Karoséria dostáva špinu z pásu pri zemi
// (rastie s body), zo zón za kolesami (zones) a zo striekancov (body, rovnomerne po ploche, rednú smerom hore). Kolesá majú
// rovnakú hodnotu po celom obvode, z jej zóny; vzor je v osiach kolesa, lebo sa kolesá točia. Hranice sú prahované šumom,
// takže vznikajú fľaky a kvapky, nie plynulý náter.

// Podiel špiny materiálu (1 = plne, menej pre svetlá, sklo a interiér); nastavuje CarModel a CarVisual.
uniform float dirt_share = 1.0;
// Koleso, ktorého zóna sa použije (0 až 3, poradie ako v DirtModel); −1 je karoséria.
uniform int dirt_wheel = -1;
// Špina karosérie 0 až 1 a špina kolies 0 až 1 (zones: ľavé predné, pravé predné, ľavé zadné, pravé zadné).
uniform float body = 0.0;
uniform vec4 zones = vec4(0.0);
// Výška zeme v osiach auta (záporná výška ťažiska) a stredy kolies v osiach auta.
uniform float ground_y = -0.53;
uniform vec3 wheel0 = vec3(-0.8, -0.3, -1.3);
uniform vec3 wheel1 = vec3(0.8, -0.3, -1.3);
uniform vec3 wheel2 = vec3(-0.8, -0.3, 1.3);
uniform vec3 wheel3 = vec3(0.8, -0.3, 1.3);

// Polomer pneumatiky (m) a farba blata (lineárne): tmavohnedá, suchá zem je svetlejšia než mokré blato.
const float DIRT_TYRE_RADIUS = 0.2916;
const vec3 DIRT_COLOUR = vec3(0.13, 0.095, 0.065);
// Výška (m) nad zemou, do ktorej siaha pás pri zemi (plne do 0.30 m, nulový nad 0.60 m).
const float DIRT_BAND_FULL = 0.30;
const float DIRT_BAND_NONE = 0.60;
// Striekance: najviac tretina plochy dverí pri plnej špine, nič na streche (nad 0.9 až 1.2 m).
const float DIRT_SPOT_COVER = 0.35;
const float DIRT_ROOF_FULL = 0.9;
const float DIRT_ROOF_NONE = 1.2;

// Dva oktávy šumu 0 až 1 s rozťahom, aby stredné hodnoty nesplývali a prah robil ostré okraje.
float dirt_noise(vec3 p) {
    float n = 0.65 * noise_grad(p).x + 0.35 * noise_grad(p * 2.13 + vec3(3.7, 1.9, 5.3)).x;
    return clamp((n - 0.5) * 1.5 + 0.5, 0.0, 1.0);
}

// Pokrytie z malej hodnoty: malé nánosy (0.3 dá pokrytie 0.51) sa ukážu, lebo šum sa prahuje až od pokrytia okolo 0.3.
float dirt_cover(float x) {
    return 1.0 - (1.0 - x) * (1.0 - x);
}

// Zóna kolesa podľa indexu (vec4 sa indexuje cez výber, aby to išlo na každej grafike).
float dirt_zone(int i) {
    if (i == 0) {
        return zones.x;
    }
    if (i == 1) {
        return zones.y;
    }
    if (i == 2) {
        return zones.z;
    }
    return zones.w;
}

vec3 dirt_wheel_at(int i) {
    if (i == 0) {
        return wheel0;
    }
    if (i == 1) {
        return wheel1;
    }
    if (i == 2) {
        return wheel2;
    }
    return wheel3;
}

// Plocha je špinavá, ak šum prekročí prah; pokrytie 1 je všade, 0 nikde (prah je vtedy nad najvyššou hodnotou šumu).
// Okraj je úzky, aby fľak mal ostrý tvar.
float dirt_mask(float cover, float n) {
    float t = 1.05 - 1.1 * cover;
    return smoothstep(t - 0.05, t + 0.05, n);
}

// Pridá špinu k albedo, drsnosti a kovovosti; vráti podiel špiny (0 až 1), ktorý sa potom použije aj na sklo.
// local a local_normal sú poloha a normála v osiach auta; mesh je poloha v osiach kolesa (pre kolesá); share je podiel
// materiálu.
float apply_dirt(vec3 local, vec3 local_normal, vec3 mesh, float share, inout vec3 albedo, inout float rough, inout float metal) {
    if (share <= 0.0) {
        return 0.0;
    }

    float m;
    float fresh;
    if (dirt_wheel >= 0) {
        // Koleso: celé rovnako podľa svojej zóny, vzor je pevný na pneumatike.
        float zone = dirt_zone(dirt_wheel);
        m = dirt_mask(zone, dirt_noise(mesh * 28.0));
        fresh = zone;
    } else {
        float height = local.y - ground_y;

        // Pás pri zemi: pri plnej špine takmer súvislý, vyššie rednúci.
        float band = dirt_cover(body) * (1.0 - smoothstep(DIRT_BAND_FULL, DIRT_BAND_NONE, height));

        // Okolie kolies: od povrchu kolesa do 0.7 m, za kolesom (v smere k zadku) ešte o polovicu viac.
        float around = 0.0;
        for (int i = 0; i < 4; i++) {
            vec3 centre = dirt_wheel_at(i);
            float gap = length(local - centre) - DIRT_TYRE_RADIUS;
            float reach = 0.7 + 0.5 * clamp((local.z - centre.z) / 0.4, 0.0, 1.0);
            around = max(around, dirt_cover(dirt_zone(i)) * (1.0 - smoothstep(0.0, reach, gap)));
        }

        float cover_band = max(band, around);
        float coarse = dirt_noise(local * 6.0);
        float fine = dirt_noise(local * 14.0);
        float m_band = dirt_mask(cover_band, mix(coarse, fine, 0.3));

        // Striekance: fľaky a kvapky na bokoch, nie na streche a nie na kapote (tam sa usadí málo).
        float up = 1.0 - 0.8 * smoothstep(0.5, 0.9, local_normal.y);
        float spots = dirt_cover(body) * DIRT_SPOT_COVER * (1.0 - smoothstep(DIRT_ROOF_FULL, DIRT_ROOF_NONE, height)) * up;
        float m_spot = dirt_mask(spots, dirt_noise(local * 30.0));

        m = max(m_band, m_spot);
        fresh = body;
    }

    m *= share;
    // Jemný tón špiny: na kolesách v osiach kolesa, na karosérii v osiach auta.
    vec3 tone_at = dirt_wheel >= 0 ? mesh : local;
    float tone = 0.8 + 0.4 * dirt_noise(tone_at * 20.0);
    albedo = mix(albedo, DIRT_COLOUR * tone, m);
    // Čerstvo mokré blato je lesklejšie než zaschnuté (0.45 a 0.9).
    rough = mix(rough, mix(0.9, 0.45, fresh), m);
    metal = mix(metal, 0.0, m);
    return m;
}
