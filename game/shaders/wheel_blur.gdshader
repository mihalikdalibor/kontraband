// Rozmazané koleso: disk pred vonkajšou stranou kolesa, ktorý sa pri rýchlom točení zmieša z ráfika (WheelBlur). Farba,
// kovovosť a drsnosť sú z profilu podľa polomeru (r / RimRadius); špina zóny kolesa ich mieša k blatu ako dirt.gdshaderinc.
// Krytie (share) ide do alfy. Disk nevrhá tieň (vypína to WheelBlur).
shader_type spatial;
render_mode cull_disabled;

// Polomer ráfika (m, mierka modelu); rovnaký ako WheelBlur.RimRadius.
const float RIM_RADIUS = 0.211;
// Farba blata (lineárne), rovnaká ako DIRT_COLOUR v dirt.gdshaderinc.
const vec3 DIRT_COLOUR = vec3(0.13, 0.095, 0.065);

// Profil 32 × 1: farba (RGB) a kovovosť (R) a drsnosť (G) od osi po ráfik; texel k má polomer k / 31.
uniform sampler2D colour_profile : filter_linear, repeat_disable;
uniform sampler2D metal_rough_profile : filter_linear, repeat_disable;
// Špina zóny kolesa (0 až 1) a krytie rozmazania (0 až 1), nastavuje WheelBlur.
uniform float zone = 0.0;
uniform float share = 0.0;

varying vec2 v_plane;

void vertex() {
    // Poloha v rovine disku (osi y a z modelu) určuje polomer.
    v_plane = VERTEX.yz;
}

void fragment() {
    float r = clamp(length(v_plane) / RIM_RADIUS, 0.0, 1.0);
    // Stred texelu k je (k + 0.5) / 32, takže polomer r sa mapuje na (r * 31 + 0.5) / 32.
    float u = (r * 31.0 + 0.5) / 32.0;
    vec3 colour = texture(colour_profile, vec2(u, 0.5)).rgb;
    vec2 metal_rough = texture(metal_rough_profile, vec2(u, 0.5)).rg;
    float dirt = smoothstep(0.15, 0.85, zone);
    ALBEDO = mix(colour, DIRT_COLOUR, dirt);
    // Blato je matné: kovovosť zmizne a drsnosť ide k 0.9 (suché) alebo 0.45 (čerstvé mokré), ako v dirt.gdshaderinc.
    METALLIC = mix(metal_rough.x, 0.0, dirt);
    ROUGHNESS = mix(metal_rough.y, mix(0.9, 0.45, zone), dirt);
    ALPHA = share;
}
