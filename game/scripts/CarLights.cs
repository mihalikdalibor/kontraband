using System;
using System.Collections.Generic;
using Godot;
using Kontraband.Physics;

namespace Kontraband.Game;

// Svetlá auta v scéne: dva svetlomety vpredu (kužeľ bez tieňa) a dve slabé červené svetlá vzadu, pri brzdení silnejšie.
// Polohy sú v osiach auta (index 0 je ľavé, 1 pravé). Svetlá sú vypnuté, keď nesvietia, aby nič nestáli. Svetlomety
// dostanú energiu z look["headlight.energy"], takže sa dá meniť za jazdy. V --headless sa nevytvárajú.
public partial class CarLights : Node3D
{
    // Kužeľ svetlometu (°), dosah (m) a sklon dolu (°): svetlo ide pred auto mierne k zemi.
    private const float SpotAngle = 32;
    private const float SpotRange = 45;
    private const float TiltDegrees = 4;
    // Energia svetlometu v objemovej hmle (od úrovne stredná): bez nej je kužeľ v hmle neviditeľný.
    private const float HeadFogEnergy = 12;
    // Svetlomety sa posúvajú o 10 cm dopredu z puzdra, aby svetlo nevychádzalo zvnútra karosérie.
    private const float HeadForward = -0.10f;
    private static readonly Color HeadColour = new(1.0f, 0.86f, 0.68f);
    // Zadné svetlá: dosah 3 m, energia pri svetlách a pri brzdení; posunú sa o 10 cm dozadu z puzdra.
    private const float TailRange = 3;
    private const float TailBack = 0.10f;
    private const float TailEnergyLights = 0.15f;
    private const float TailEnergyBrake = 0.8f;
    private static readonly Color TailColour = new(1.0f, 0.05f, 0.03f);

    private readonly ParamSet _look;
    private readonly SpotLight3D[] _heads = new SpotLight3D[2];
    private readonly OmniLight3D[] _tails = new OmniLight3D[2];
    private bool _lastHeadlights;
    private bool _lastBrake;
    private float _lastHeadEnergy = float.NaN;

    // headlamps a taillamps: po dvoch polohách v osiach auta (ľavé, pravé), look: nastavenie vzhľadu.
    public CarLights(IReadOnlyList<Vector3> headlamps, IReadOnlyList<Vector3> taillamps, ParamSet look)
    {
        ArgumentNullException.ThrowIfNull(headlamps);
        ArgumentNullException.ThrowIfNull(taillamps);
        ArgumentNullException.ThrowIfNull(look);
        if (headlamps.Count != 2 || taillamps.Count != 2)
        {
            throw new ArgumentException("Svetlá sú dve vpredu a dve vzadu.");
        }

        _look = look;
        var tilt = new Vector3(-TiltDegrees, 0, 0);
        for (int i = 0; i < 2; i++)
        {
            // Bez tieňa: tieňová mapa svetlometu stála veľa snímok za sekundu v lese (meranie na stanici 8 s jazdou).
            _heads[i] = new SpotLight3D
            {
                Position = headlamps[i] + new Vector3(0, 0, HeadForward),
                RotationDegrees = tilt,
                SpotAngle = SpotAngle,
                SpotRange = SpotRange,
                LightColor = HeadColour,
                LightVolumetricFogEnergy = HeadFogEnergy,
                ShadowEnabled = false,
                Visible = false,
            };
            AddChild(_heads[i]);

            _tails[i] = new OmniLight3D
            {
                Position = taillamps[i] + new Vector3(0, 0, TailBack),
                OmniRange = TailRange,
                LightColor = TailColour,
                ShadowEnabled = false,
                Visible = false,
            };
            AddChild(_tails[i]);
        }
    }

    // Zapne alebo vypne svetlá v tomto snímku; zmena sa robí iba pri zmene stavu alebo energie.
    public void Set(bool headlights, bool brake)
    {
        float headEnergy = headlights ? (float)_look["headlight.energy"] : 0;
        if (headlights == _lastHeadlights && brake == _lastBrake && headEnergy == _lastHeadEnergy)
        {
            return;
        }

        _lastHeadlights = headlights;
        _lastBrake = brake;
        _lastHeadEnergy = headEnergy;
        foreach (var head in _heads)
        {
            head.Visible = headlights;
            head.LightEnergy = headEnergy;
        }

        float tailEnergy = brake ? TailEnergyBrake : headlights ? TailEnergyLights : 0;
        foreach (var tail in _tails)
        {
            tail.Visible = tailEnergy > 0;
            tail.LightEnergy = tailEnergy;
        }
    }
}
