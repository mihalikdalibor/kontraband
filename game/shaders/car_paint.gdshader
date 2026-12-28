// Povrchy auta: jeden shader pre lak, plast, kov, svetlá, disky, pneumatiky aj sklá; materiály sa líšia iba parametrami,
// ktoré nastavuje CarModel. Lak má priehľadný lak (clearcoat) a jemné orošenie v normále. Sklá sa robia z toho istého kódu
// s definíciou CAR_GLASS, ktorú pred kód vloží CarModel; iba tak sa sklo dostane do priehľadného prechodu, kým ostatné
// plochy ostávajú nepriehľadné. Bez modelu (náhradné auto) sa karoséria kreslí s definíciou CAR_VERTEX_COLOUR: farba
// je z vrcholov a alfa vrcholu je podiel špiny (sklo a svetlá menej). Špinu pridáva dirt.gdshaderinc.
shader_type spatial;

uniform vec3 base_colour = vec3(0.3);
// Textúra sa násobí farbou; bez textúry je biela, takže platí iba farba.
uniform sampler2D albedo_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable, hint_default_white;
uniform float roughness = 0.5;
uniform float metallic = 0.0;
// Sila priehľadného laku (0 až 1) a jeho drsnosť.
uniform float clearcoat = 0.0;
uniform float clearcoat_roughness = 0.1;
// Sila orošenia: o koľko sa normála vychyľuje podľa šumu; 0 = hladký povrch.
uniform float peel = 0.0;
// Priehľadnosť skla (iba s CAR_GLASS).
uniform float alpha = 1.0;
uniform vec3 emission_colour = vec3(0.0);
uniform float emission_energy = 0.0;
// Inverzia svetovej transformácie auta; nastavuje CarModel každý snímok. Z nej sa počíta poloha v osiach auta.
uniform mat4 car_inverse = mat4(1.0);

// Orošenie: vlnová dĺžka asi 4 mm; vzdialenosť (m) od kamery, v ktorej sa stráca (od úplného po žiadne).
const float PEEL_FREQUENCY = 250.0;
const float PEEL_FADE_NEAR = 2.5;
const float PEEL_FADE_FAR = 8.0;
// Lak sa vytráca pri skalárnom súčine normály a pohľadu medzi týmito hodnotami; plochy hranou k oku nemajú biely lesk.
const float COAT_FADE_FROM = 0.02;
const float COAT_FADE_TO = 0.35;
// Najmenší súčin normály a pohľadu: pod ním sa normála vychýli k oku, aby hrany neboli ostré a tmavé.
const float MIN_FACING = 0.12;
// Odraz smerom nadol (Y sveta) sa stmavuje od GROUND_FROM po GROUND_TO, lebo pod autom je zem, nie obloha.
const float GROUND_FROM = -0.30;
const float GROUND_TO = 0.15;
// Jas zeme v odraze: základná vrstva 0.35, priehľadný lak 0.1, lebo lak odráža svetlo najmä zo smeru oblohy.
const float GROUND_DIM_BASE = 0.35;
const float GROUND_DIM_COAT = 0.1;

// Poloha a normála v osiach auta (počiatok v ťažisku, Y hore, −Z dopredu); na špinu a na orošenie, ktoré sa s autom hýbe.
varying vec3 v_local;
varying vec3 v_local_normal;
// Poloha vrcholu v osiach siete: kolesá sa točia, takže vzor špiny na nich zostáva na pneumatike.
varying vec3 v_mesh;

float hash13(vec3 p) {
    p = fract(p * 0.1031);
    p += dot(p, p.zyx + 31.32);
    return fract((p.x + p.y) * p.z);
}

// Hodnotový šum s deriváciou: x = hodnota, yzw = gradient.
vec4 noise_grad(vec3 x) {
    vec3 i = floor(x);
    vec3 w = fract(x);
    vec3 u = w * w * w * (w * (w * 6.0 - 15.0) + 10.0);
    vec3 du = 30.0 * w * w * (w * (w - 2.0) + 1.0);
    float a = hash13(i);
    float b = hash13(i + vec3(1.0, 0.0, 0.0));
    float c = hash13(i + vec3(0.0, 1.0, 0.0));
    float d = hash13(i + vec3(1.0, 1.0, 0.0));
    float e = hash13(i + vec3(0.0, 0.0, 1.0));
    float f = hash13(i + vec3(1.0, 0.0, 1.0));
    float g = hash13(i + vec3(0.0, 1.0, 1.0));
    float h = hash13(i + vec3(1.0, 1.0, 1.0));
    float k1 = b - a;
    float k2 = c - a;
    float k3 = e - a;
    float k4 = a - b - c + d;
    float k5 = a - c - e + g;
    float k6 = a - b - e + f;
    float k7 = -a + b + c - d + e - f - g + h;
    float value = a + k1 * u.x + k2 * u.y + k3 * u.z + k4 * u.x * u.y + k5 * u.y * u.z + k6 * u.z * u.x + k7 * u.x * u.y * u.z;
    vec3 gradient = du * vec3(k1 + k4 * u.y + k6 * u.z + k7 * u.y * u.z,
                              k2 + k5 * u.z + k4 * u.x + k7 * u.z * u.x,
                              k3 + k6 * u.x + k5 * u.y + k7 * u.x * u.y);
    return vec4(value, gradient);
}

// Špina (uniformy body, zones, dirt_share, dirt_wheel a stredy kolies) je v dirt.gdshaderinc; ide za funkcie šumu vyššie.
#include "res://shaders/dirt.gdshaderinc"

void vertex() {
    mat4 to_car = car_inverse * MODEL_MATRIX;
    v_local = (to_car * vec4(VERTEX, 1.0)).xyz;
    v_local_normal = (to_car * vec4(NORMAL, 0.0)).xyz;
    v_mesh = VERTEX;
}

// Jas odrazu: smer pod horizontom (Y sveta) je zem a stlmí sa na dim; nad GROUND_TO je plný jas.
float ground_factor(vec3 mirrored, float dim) {
    return mix(dim, 1.0, smoothstep(GROUND_FROM, GROUND_TO, mirrored.y));
}

void fragment() {
    vec3 albedo = base_colour * texture(albedo_tex, UV).rgb;
    float share = dirt_share;
#ifdef CAR_VERTEX_COLOUR
    // Náhradné auto: farba z vrcholov (sRGB na lineárnu) a podiel špiny z alfy vrcholu.
    albedo *= pow(COLOR.rgb, vec3(2.2));
    share *= COLOR.a;
#endif
    float rough = roughness;
    float metal = metallic;
    float cover = apply_dirt(v_local, normalize(v_local_normal), v_mesh, share, albedo, rough, metal);

    // Lak používa geometrickú normálu (pred orosením), aby sa orosenie ukazovalo iba v základnej vrstve.
    vec3 geo_normal = normalize(NORMAL);

    if (peel > 0.0) {
        // Gradient šumu je v osiach auta; do osí pohľadu sa prenesie cez svet (otočenie auta je v car_inverse).
        float fade = 1.0 - smoothstep(PEEL_FADE_NEAR, PEEL_FADE_FAR, length(VERTEX));
        vec3 gradient = noise_grad(v_local * PEEL_FREQUENCY).yzw;
        vec3 view_gradient = mat3(VIEW_MATRIX) * (transpose(mat3(car_inverse)) * gradient);
        NORMAL = normalize(NORMAL - peel * fade * (view_gradient - dot(view_gradient, NORMAL) * NORMAL));
    }

    // Lak sa stratí na hranách a v odrazoch zo zeme: na hrane by odrážal jasnú oblohu ako biele bodky.
    vec3 coat_mirror = mat3(INV_VIEW_MATRIX) * reflect(-VIEW, geo_normal);
    float coat_view = smoothstep(COAT_FADE_FROM, COAT_FADE_TO, dot(geo_normal, VIEW))
        * ground_factor(coat_mirror, GROUND_DIM_COAT);
    // Základná vrstva: pod MIN_FACING sa normála vychýli k oku, aby hrana nemala ostrý prechod.
    NORMAL = normalize(NORMAL + VIEW * max(MIN_FACING - dot(NORMAL, VIEW), 0.0));
    vec3 mirrored = mat3(INV_VIEW_MATRIX) * reflect(-VIEW, NORMAL);
    float gloss = max(clearcoat, 1.0 - rough);
    AO = mix(1.0, ground_factor(mirrored, GROUND_DIM_BASE), gloss * gloss);
    AO_LIGHT_AFFECT = 0.0;

    ALBEDO = albedo;
    ROUGHNESS = rough;
    METALLIC = metal;
    // Priehľadný lak sa pod špinou nevidí, inak by odrážal oblohu a špina by bola šedá; špina sama odráža menej.
    CLEARCOAT = clearcoat * (1.0 - cover) * coat_view;
    SPECULAR = mix(0.5, 0.3, cover);
    CLEARCOAT_ROUGHNESS = clearcoat_roughness;
    EMISSION = emission_colour * emission_energy;
#ifdef CAR_GLASS
    // Špina na skle je nepriehľadnejšia (podiel špiny je na skle najviac 0.25).
    ALPHA = mix(alpha, 1.0, cover);
#endif
}
