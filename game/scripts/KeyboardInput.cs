using System;
using Godot;
using Kontraband.Physics;

namespace Kontraband.Game;

// Klávesnica ako zdroj povelov pre auto. Číta fyzické klávesy, takže na rozložení klávesnice nezáleží.
// Bez zamerania okna alebo s aktívnym textovým poľom vráti nuly.
public partial class KeyboardInput : Node
{
    private static readonly Key[] ControlKeys =
    [
        Key.W, Key.Up, Key.S, Key.Down, Key.A, Key.Left, Key.D, Key.Right, Key.Space, Key.E, Key.Q, Key.I,
    ];

    // Po strate okna sa koniec držania klávesy nemusel zachytiť, takže držané klávesy sa nerátajú, kým sa všetky nepustia.
    private bool _waitForRelease;

    public DriverCommands Read()
    {
        if (!HasKeyboardFocus())
        {
            return default;
        }

        if (_waitForRelease)
        {
            if (AnyControlHeld())
            {
                return default;
            }

            _waitForRelease = false;
        }

        return Map(Input.IsPhysicalKeyPressed);
    }

    // Smer zmeny tlaku v pneumatikách: −1 pri držaní V (upúšťa), +1 pri držaní F (dofukuje), inak 0. Rovnaké podmienky ako Read.
    public int PressureDirection()
    {
        if (!HasKeyboardFocus() || _waitForRelease)
        {
            return 0;
        }

        return MapPressure(Input.IsPhysicalKeyPressed);
    }

    // Čisté mapovanie V a F na smer tlaku; keď sú obe alebo žiadna, smer je 0.
    public static int MapPressure(Func<Key, bool> isPressed) => (isPressed(Key.F) ? 1 : 0) - (isPressed(Key.V) ? 1 : 0);

    // Čisté mapovanie kláves na povely; isPressed hovorí, či je klávesa stlačená. Vďaka tomu sa dá overiť bez okna.
    public static DriverCommands Map(Func<Key, bool> isPressed)
    {
        return new DriverCommands
        {
            Throttle = Held(isPressed, Key.W, Key.Up) ? 1 : 0,
            Brake = Held(isPressed, Key.S, Key.Down) ? 1 : 0,
            Steer = (Held(isPressed, Key.D, Key.Right) ? 1 : 0) - (Held(isPressed, Key.A, Key.Left) ? 1 : 0),
            Handbrake = Held(isPressed, Key.Space) ? 1 : 0,
            ShiftUp = Held(isPressed, Key.E),
            ShiftDown = Held(isPressed, Key.Q),
            Starter = Held(isPressed, Key.I),
        };
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMWindowFocusOut)
        {
            _waitForRelease = true;
        }
    }

    private bool HasKeyboardFocus() =>
        GetWindow().HasFocus() && GetViewport().GuiGetFocusOwner() is not LineEdit;

    private static bool Held(Func<Key, bool> isPressed, Key key, Key alternative = Key.None) =>
        isPressed(key) || (alternative != Key.None && isPressed(alternative));

    private static bool AnyControlHeld()
    {
        foreach (var key in ControlKeys)
        {
            if (Input.IsPhysicalKeyPressed(key))
            {
                return true;
            }
        }

        return false;
    }
}
