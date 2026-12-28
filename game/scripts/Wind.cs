using System;
using Godot;
using Kontraband.Physics;

namespace Kontraband.Game;

// Vietor pre celú scénu: WindField z jadra drží stredný vietor, poryvy a posun vzoru. Každú snímku ho posunie podľa look.json
// (wind.speed, wind.gust, wind.direction) a pošle do globálnych uniforiem, ktoré čítajú tráva, podrast, stromy a lístie.
// V --headless sa krok počíta (skúška vidí posun), uniformy sa neposielajú, lebo bez grafiky nemajú účinok.
public partial class Wind : Node
{
    // Kľúče look.json, ktoré číta vietor; skúška vzhľadu stráži, že sú v súbore.
    public static readonly string[] ReadKeys = ["wind.speed", "wind.gust", "wind.direction"];

    private readonly ParamSet _look;
    private readonly bool _sendUniforms;

    // look: hodnoty vzhľadu (ParamSet sa mení za jazdy, Wind číta vždy aktuálne); sendUniforms: false v --headless.
    public Wind(ParamSet look, bool sendUniforms)
    {
        ArgumentNullException.ThrowIfNull(look);
        _look = look;
        _sendUniforms = sendUniforms;
    }

    // Vietor, ktorý čítajú lístie (rýchlosť v mieste) a skúška (posun vzoru).
    public WindField Field { get; } = new();

    public override void _Process(double delta)
    {
        Field.Step(delta, _look["wind.speed"], _look["wind.direction"], _look["wind.gust"]);
        if (!_sendUniforms)
        {
            return;
        }

        RenderingServer.GlobalShaderParameterSet("wind_vector", new Vector2((float)Field.VectorX, (float)Field.VectorZ));
        RenderingServer.GlobalShaderParameterSet("wind_travel", new Vector2((float)Field.TravelX, (float)Field.TravelZ));
        RenderingServer.GlobalShaderParameterSet("wind_gust", (float)Field.Gust);
    }
}
