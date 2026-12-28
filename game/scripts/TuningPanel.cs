using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Godot;
using Kontraband.Physics;

namespace Kontraband.Game;

// Ladiaci panel (F2, vpravo): všetky číselné parametre troch dátových súborov. Riadky sa vytvoria raz; zmena hodnoty
// len prekreslí riadky, zoznam sa neskladá nanovo.
public partial class TuningPanel : PanelContainer
{
    private const float PanelWidth = 600;
    private const float PanelMargin = 16;
    // Panel končí nad ukazovateľom rýchlosti v pravom dolnom rohu (pri 900 px výšky okna).
    private const float PanelBottomAnchor = 0.66f;
    // Najdlhší názov (napr. „rozšírenie zorného uhla pri jazde“) sa zmestí bez orezania aj s diakritikou.
    private const float KeyWidth = 310;
    // Hodnota je textové pole a dve tlačidlá; spolu s názvom a jednotkou sa zmestia do šírky panela.
    private const float FieldWidth = 100;
    private const float StepButtonWidth = 24;
    private const float UnitWidth = 70;
    // Bez pevných medzí: Godot potrebuje konečné hranice, ale sú tak ďaleko, že ich hráč nedosiahne.
    private const double SpinLimit = 1e15;
    // Podržané tlačidlo: krok sa zopakuje po 0.4 s a potom desaťkrát za sekundu.
    private const double RepeatDelay = 0.4;
    private const double RepeatInterval = 0.1;

    private static readonly Color Amber = new(1f, 0.78f, 0.25f);
    private static readonly Color Pale = new(0.92f, 0.92f, 0.85f);
    private static readonly Color Muted = new(0.68f, 0.70f, 0.68f);
    private static readonly Color Alarm = new(1f, 0.45f, 0.35f);

    private readonly TuningStore _store;
    private readonly List<Row> _rows = new();
    private readonly List<Group> _groups = new();
    private readonly Label _status;
    private readonly Button _save;
    private readonly StyleBoxFlat _changedStyle = new() { BgColor = new Color(1f, 0.78f, 0.25f, 0.16f) };
    private int _seenVersion = -1;
    private string _seenStatus = "";
    // Podržané tlačidlo: riadok, smer kroku (+1 alebo −1), čas držania a čas ďalšieho opakovania.
    private TuningEntry? _heldEntry;
    private int _heldDirection;
    private double _heldFor;
    private double _nextRepeat;

    public TuningPanel(TuningStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;

        MouseFilter = MouseFilterEnum.Stop;
        AddThemeFontSizeOverride("font_size", 16);
        AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0, 0, 0, 0.72f),
            ContentMarginLeft = 12,
            ContentMarginRight = 12,
            ContentMarginTop = 10,
            ContentMarginBottom = 10,
        });
        AnchorLeft = 1;
        AnchorRight = 1;
        AnchorTop = 0;
        AnchorBottom = PanelBottomAnchor;
        OffsetLeft = -PanelWidth - PanelMargin;
        OffsetRight = -PanelMargin;
        OffsetTop = PanelMargin;
        OffsetBottom = 0;

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 6);
        AddChild(column);

        column.AddChild(MakeLabel("Ladenie za jazdy", 24, Amber));
        var hint = MakeLabel("Hodnotu možno napísať priamo (desatinná čiarka je v poriadku). Enter alebo Esc uvoľní pole, potom klávesy opäť riadia auto. F2 panel skryje.", 13, Muted);
        hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(hint);

        var search = new LineEdit
        {
            PlaceholderText = "hľadať parameter, napr. tuhosť",
            ClearButtonEnabled = true,
        };
        ConfigureTextField(search);
        search.TextChanged += OnSearchChanged;
        column.AddChild(search);

        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", 10);
        _save = new Button { Text = "Uložiť", FocusMode = Control.FocusModeEnum.None };
        _save.Pressed += OnSave;
        var reset = new Button { Text = "Vrátiť všetko", FocusMode = Control.FocusModeEnum.None };
        reset.Pressed += OnReset;
        buttons.AddChild(_save);
        buttons.AddChild(reset);
        column.AddChild(buttons);

        _status = MakeLabel("", 15, Pale);
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(_status);

        // Zoznam sa posúva kolieskom; ani zoznam, ani tlačidlá nesmú brať zameranie, aby klávesy ostali autu.
        var scroll = new ScrollContainer
        {
            FocusMode = Control.FocusModeEnum.None,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
        };
        var list = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 2);
        scroll.AddChild(list);
        column.AddChild(scroll);

        BuildRows(list);
        RefreshAll();
    }

    // Počet vytvorených riadkov; zhodný s počtom parametrov v dátových súboroch.
    public int RowCount => _rows.Count;

    // Počet snímok, v ktorých bol panel viditeľný.
    public int FrameCount { get; private set; }

    // Hodnota, ktorú riadok zobrazuje (číslo z textu v poli), alebo null, ak taký kľúč nie je alebo text nie je číslo.
    public double? ShownValue(string key)
    {
        foreach (var row in _rows)
        {
            if (row.Entry.Key == key)
            {
                return TryParseInput(row.Edit.Text, out double value) ? value : null;
            }
        }

        return null;
    }

    // Tlačidlo Uložiť; skúška ho stlačí rovnako ako hráč.
    public Button SaveButton => _save;

    // Textové pole hodnoty daného parametra, alebo null, ak taký kľúč nie je.
    public LineEdit? EditorFor(string key)
    {
        foreach (var row in _rows)
        {
            if (row.Entry.Key == key)
            {
                return row.Edit;
            }
        }

        return null;
    }

    public override void _Process(double delta)
    {
        if (!Visible)
        {
            StopHold();
            return;
        }

        FrameCount++;
        if (_store.Version != _seenVersion)
        {
            RefreshAll();
        }
        else if (_store.Status != _seenStatus)
        {
            UpdateStatus();
        }

        UpdateHold(delta);
    }

    // Slovenský názov skupiny podľa predpony kľúča; skúška v SelfTest kontroluje, že každá predpona má názov.
    internal static string GroupTitle(TuningEntry entry)
    {
        string prefix = entry.Key.Split('.')[0];
        if (entry.Section == TuningStore.SurfaceSection && prefix is ("asphalt" or "grass" or "dirt" or "slick"))
        {
            return "povrchy";
        }

        return prefix switch
        {
            "soil" => "zem a blato",
            "tree" => "stromy",
            "winch" => "navijak",
            "service" => "obsluha",
            "mass" => "hmotnosť",
            "body" => "karoséria",
            "aero" => "aerodynamika",
            "wheel" => "kolesá",
            "susp" => "pruženie",
            "tyre" => "pneumatika",
            "engine" => "motor",
            "clutch" => "spojka",
            "gearbox" => "prevodovka",
            "drive" => "pohon",
            "brake" => "brzdy",
            "abs" => "ABS",
            "steer" => "riadenie",
            "keyboard" => "klávesnica",
            "camera" => "kamera",
            "audio" => "zvuk",
            "sun" => "slnko",
            "sky" => "obloha",
            "ambient" => "okolité svetlo",
            "fog" => "hmla",
            "exposure" => "expozícia",
            "colour" => "farby",
            "grade" => "krivka obrazu",
            "ssao" => "tmavé kúty",
            "grass" => "tráva",
            "headlight" => "svetlomety",
            "dirt" => "špina na aute",
            "wind" => "vietor",
            "obstacle" => "prekážky",
            _ => prefix,
        };
    }

    // Krok šípok je 1 % pôvodnej hodnoty zaokrúhlený na 1, 2 alebo 5 (násobky desiatok). Pri pôvodnej hodnote 0 je krok 0.01.
    private static double ArrowStep(double original)
    {
        double raw = Math.Abs(original) * 0.01;
        if (!(raw > 0))
        {
            raw = 0.01;
        }

        double scale = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double mantissa = raw / scale;
        double nice = mantissa < 1.5 ? 1 : mantissa < 3.5 ? 2 : mantissa < 7.5 ? 5 : 10;
        return nice * scale;
    }

    // Malé písmená bez diakritiky, aby hľadanie „tuhost“ našlo „tuhosť“.
    private static string Fold(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (char c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(char.ToLowerInvariant(c));
            }
        }

        return builder.ToString();
    }

    private static string NameFor(TuningEntry entry) => entry.Label.Length > 0 ? entry.Label : entry.Key;

    private static string TooltipFor(TuningEntry entry)
    {
        var lines = new List<string> { entry.Key };
        if (entry.Source is not null)
        {
            lines.Add($"Zdroj: {entry.Source}");
        }

        if (entry.Estimate is not null)
        {
            lines.Add($"Odhad: {entry.Estimate}");
        }

        lines.Add($"Pôvodná hodnota: {ShownNumber.Fixed(entry.Original, "0.########")} {entry.Unit}");
        return string.Join("\n", lines);
    }

    // Desatinná čiarka sa berie ako bodka; výsledok musí byť konečné číslo.
    private static bool TryParseInput(string text, out double value) =>
        double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

    private void BuildRows(VBoxContainer list)
    {
        string? currentTitle = null;
        Group? group = null;
        foreach (var entry in _store.Entries)
        {
            string title = GroupTitle(entry);
            if (title != currentTitle || group is null)
            {
                currentTitle = title;
                var header = MakeLabel(title, 19, Amber);
                header.AddThemeConstantOverride("line_spacing", 4);
                list.AddChild(header);
                group = new Group(title, header);
                _groups.Add(group);
            }

            var row = BuildRow(entry);
            group.Rows.Add(row);
            _rows.Add(row);
            list.AddChild(row.Box);
        }
    }

    private Row BuildRow(TuningEntry entry)
    {
        string tooltip = TooltipFor(entry);
        var box = new PanelContainer { MouseFilter = MouseFilterEnum.Pass, TooltipText = tooltip };
        var line = new HBoxContainer();
        line.AddThemeConstantOverride("separation", 8);
        box.AddChild(line);

        var key = MakeLabel(NameFor(entry), 15, Pale);
        key.CustomMinimumSize = new Vector2(KeyWidth, 0);
        key.ClipText = true;
        key.MouseFilter = MouseFilterEnum.Pass;
        key.TooltipText = tooltip;
        line.AddChild(key);

        var field = new HBoxContainer();
        field.AddThemeConstantOverride("separation", 4);
        var edit = new LineEdit
        {
            CustomMinimumSize = new Vector2(FieldWidth, 0),
            SelectAllOnFocus = true,
            TooltipText = tooltip,
            Text = ShownNumber.Significant(entry.Value),
        };
        field.AddChild(edit);
        field.AddChild(StepButton("−", "Zníži o krok", entry, -1));
        field.AddChild(StepButton("+", "Zvýši o krok", entry, 1));
        line.AddChild(field);

        var unit = MakeLabel(entry.Unit, 14, Muted);
        unit.CustomMinimumSize = new Vector2(UnitWidth, 0);
        unit.MouseFilter = MouseFilterEnum.Pass;
        unit.TooltipText = tooltip;
        line.AddChild(unit);

        var row = new Row(entry, box, key, edit);
        ConfigureValueField(edit, row);
        return row;
    }

    // Tlačidlo bez zamerania, aby klávesy ostali autu. Krok sa urobí pri stlačení a pri podržaní sa opakuje.
    private Button StepButton(string text, string tooltip, TuningEntry entry, int direction)
    {
        var button = new Button
        {
            Text = text,
            FocusMode = Control.FocusModeEnum.None,
            CustomMinimumSize = new Vector2(StepButtonWidth, 0),
            TooltipText = tooltip,
        };
        button.ButtonDown += () => BeginHold(entry, direction);
        button.ButtonUp += StopHold;
        return button;
    }

    private void BeginHold(TuningEntry entry, int direction)
    {
        // Rozpísaný text sa potvrdí skôr, než krok zmení hodnotu, aby krok išiel z toho, čo hráč vidí.
        if (GetViewport().GuiGetFocusOwner() is LineEdit editor)
        {
            editor.ReleaseFocus();
        }

        Nudge(entry, direction);
        _heldEntry = entry;
        _heldDirection = direction;
        _heldFor = 0;
        _nextRepeat = RepeatDelay;
    }

    private void StopHold() => _heldEntry = null;

    private void UpdateHold(double delta)
    {
        if (_heldEntry is null)
        {
            return;
        }

        // Ak sa tlačidlo pustilo mimo neho a signál nedorazil, držanie sa zastaví tu.
        if (!Input.IsMouseButtonPressed(MouseButton.Left))
        {
            StopHold();
            return;
        }

        var entry = _heldEntry;
        _heldFor += delta;
        while (_heldFor >= _nextRepeat)
        {
            _nextRepeat += RepeatInterval;
            Nudge(entry, _heldDirection);
        }
    }

    // Krok z hodnoty zaokrúhlený na násobok kroku (rovnako ako šípky SpinBoxu); zmena ide cez store.
    private void Nudge(TuningEntry entry, int direction)
    {
        double step = ArrowStep(entry.Original);
        double value = Math.Round((entry.Value + direction * step) / step) * step;
        _store.Set(entry.Section, entry.Key, value);
        RefreshAll();
    }

    // Potvrdenie textu (Enter alebo strata zamerania). Ak je text rovnaký ako zobrazená hodnota, nič sa nemení.
    // Inak sa text prevedie na číslo; ak sa to nedá, hodnota ostane a v stave je hlásenie. Vracia false pri odmietnutí.
    private bool CommitText(Row row)
    {
        bool accepted = true;
        string typed = row.Edit.Text;
        if (typed != ShownNumber.Significant(row.Entry.Value))
        {
            string text = typed.Trim();
            if (!TryParseInput(text, out double value))
            {
                _store.Report($"„{text}“ nie je číslo.", true);
                accepted = false;
            }
            else if (Math.Abs(value) > SpinLimit)
            {
                _store.Report($"„{text}“ je mimo rozsahu.", true);
                accepted = false;
            }
            else
            {
                accepted = _store.Set(row.Entry.Section, row.Entry.Key, value) is null;
            }
        }

        RefreshAll();
        return accepted;
    }

    private void OnSearchChanged(string text)
    {
        string query = Fold(text);
        foreach (var group in _groups)
        {
            bool groupMatches = Fold(group.Title).Contains(query, StringComparison.Ordinal);
            bool any = false;
            foreach (var row in group.Rows)
            {
                bool match = query.Length == 0 || groupMatches
                    || Fold(row.Entry.Label).Contains(query, StringComparison.Ordinal)
                    || row.Entry.Key.Contains(query, StringComparison.OrdinalIgnoreCase);
                row.Box.Visible = match;
                any |= match;
            }

            group.Header.Visible = any;
        }
    }

    // Rozpísaný text v poli sa potvrdí pred uložením, aby sa uložilo to, čo hráč vidí. Ak text nie je platný,
    // ostane hlásenie o odmietnutí a nič sa neuloží.
    private void OnSave()
    {
        if (GetViewport().GuiGetFocusOwner() is LineEdit editor && _rows.Find(item => item.Edit == editor) is { } row)
        {
            bool accepted = CommitText(row);
            editor.ReleaseFocus();
            if (!accepted)
            {
                UpdateStatus();
                return;
            }
        }

        _store.Save();
        UpdateStatus();
    }

    private void OnReset()
    {
        _store.ResetAll();
        RefreshAll();
    }

    // Prekreslí hodnoty a zvýraznenie všetkých riadkov bez prestavby zoznamu. Text sa prepíše aj v poli, v ktorom sa píše,
    // lebo inak by sa rozpísaný starý text pri potvrdení vrátil späť (napr. po „Vrátiť všetko“).
    private void RefreshAll()
    {
        foreach (var row in _rows)
        {
            bool changed = row.Entry.Changed;
            if (changed)
            {
                row.Box.AddThemeStyleboxOverride("panel", _changedStyle);
                row.Key.AddThemeColorOverride("font_color", Amber);
            }
            else
            {
                row.Box.RemoveThemeStyleboxOverride("panel");
                row.Key.RemoveThemeColorOverride("font_color");
            }

            string text = ShownNumber.Significant(row.Entry.Value);
            if (row.Edit.Text != text)
            {
                row.Edit.Text = text;
            }
        }

        _seenVersion = _store.Version;
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        _seenStatus = _store.Status;
        _status.Text = _store.Status;
        _status.AddThemeColorOverride("font_color", _store.StatusIsError ? Alarm : Pale);
    }

    // Hodnota sa potvrdí Enterom alebo stratou zamerania. Esc vráti pôvodný text a uvoľní pole; Esc sa nepošle ďalej
    // (inak by sa ukončila hra).
    private void ConfigureValueField(LineEdit edit, Row row)
    {
        edit.FocusMode = Control.FocusModeEnum.Click;
        edit.TextSubmitted += _ =>
        {
            CommitText(row);
            edit.ReleaseFocus();
        };
        edit.FocusExited += () => CommitText(row);
        edit.GuiInput += @event =>
        {
            if (@event is InputEventKey { Pressed: true, Keycode: Key.Escape })
            {
                edit.Text = ShownNumber.Significant(row.Entry.Value);
                edit.ReleaseFocus();
                GetViewport().SetInputAsHandled();
            }
        };
    }

    // Textové pole sa zameria len kliknutím; Enter alebo Esc ho uvoľní a Esc sa nepošle ďalej (inak by sa ukončila hra).
    private void ConfigureTextField(LineEdit field)
    {
        field.FocusMode = Control.FocusModeEnum.Click;
        field.TextSubmitted += _ => field.ReleaseFocus();
        field.GuiInput += @event =>
        {
            if (@event is InputEventKey { Pressed: true, Keycode: Key.Escape })
            {
                field.ReleaseFocus();
                GetViewport().SetInputAsHandled();
            }
        };
    }

    private static Label MakeLabel(string text, int fontSize, Color colour)
    {
        var label = new Label { Text = text, MouseFilter = MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", fontSize);
        label.AddThemeColorOverride("font_color", colour);
        return label;
    }

    private sealed class Group
    {
        public Group(string title, Label header)
        {
            Title = title;
            Header = header;
        }

        public string Title { get; }

        public Label Header { get; }

        public List<Row> Rows { get; } = new();
    }

    private sealed record Row(TuningEntry Entry, PanelContainer Box, Label Key, LineEdit Edit);
}
