namespace Nevada;

/// <summary>
/// Ventana de configuración por secciones. Los cambios se aplican en vivo;
/// "Guardar" los conserva y "Cancelar" (o la ✕) regresa a como estaba.
/// </summary>
internal sealed class SettingsForm : Form
{
    private readonly Settings _settings;
    private readonly Action _apply;
    private readonly string _original;   // copia de los valores al abrir, para Cancelar

    private readonly TrackBar _density, _burnDur;
    private readonly Label _densityValue, _burnDurValue;
    private readonly CheckBox _variation, _plow, _cat, _monkeys, _ufo, _drag, _burn, _updates;
    private readonly ComboBox _burnStyle;

    private static readonly (string Name, BurnStyle Style)[] Styles =
    {
        ("Fuego clásico", BurnStyle.Fuego), ("Fuego mágico", BurnStyle.Magico),
        ("Fuego verde", BurnStyle.Verde), ("Papel (sin flamas)", BurnStyle.Papel),
    };

    public SettingsForm(Settings settings, Action apply)
    {
        _settings = settings;
        _apply = apply;
        _original = System.Text.Json.JsonSerializer.Serialize(settings);

        Text = "Nevada · Configuración";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        Font = new Font("Segoe UI", 9.5f);
        ShowInTaskbar = true;
        TopMost = true;

        int y = 12;

        // ---------------- Nieve
        Section("Nieve", ref y);
        _densityValue = ValueLabel(y - 26);
        _density = new TrackBar
        {
            Minimum = (int)(Settings.MinDensity * 100), Maximum = (int)(Settings.MaxDensity * 100),
            SmallChange = 5, LargeChange = 25, TickFrequency = 25,
            Value = (int)Math.Round(settings.Density * 100),
            Location = new Point(12, y), Size = new Size(396, 45),
        };
        _density.ValueChanged += (_, _) => OnChanged();
        Controls.Add(_density);
        y += 44;
        Hint("Poquita", 18, y);
        Hint("Ventisca", 345, y);
        y += 26;

        int x = 18;
        foreach (var (name, value) in new[] { ("Ligera", 0.5f), ("Normal", 1f), ("Mucha", 1.8f), ("Tormenta", 2.6f) })
        {
            var b = new Button { Text = name, Location = new Point(x, y), Size = new Size(90, 28) };
            b.Click += (_, _) => _density.Value = (int)Math.Round(value * 100);
            Controls.Add(b);
            x += 97;
        }
        y += 38;
        _variation = Check("Variación natural (la nevada sube y baja sola)", settings.NaturalVariation, ref y);

        // ---------------- Extras
        y += 8;
        Section("Extras", ref y);
        _plow = Check("Barredora: limpia el suelo cuando hay mucha nieve", settings.PlowEnabled, ref y);
        _cat = Check("Gatos que tiran la nieve de las ventanas", settings.CatEnabled, ref y);
        _monkeys = Check("Changos columpiándose por el borde de arriba", settings.MonkeysEnabled, ref y);
        _ufo = Check("Ovni que cruza en las horas dobles (11:11, 12:12…)", settings.UfoEnabled, ref y);
        _drag = Check("Arrastrar los muñecos con el mouse", settings.DragEnabled, ref y);

        // ---------------- Quemar ventanas
        y += 8;
        Section("Quemar ventanas", ref y);
        _burn = Check("Quemar las ventanas al cerrarlas", settings.BurnEnabled, ref y);

        Controls.Add(new Label { Text = "Estilo", Location = new Point(18, y + 4), AutoSize = true });
        _burnStyle = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(110, y), Size = new Size(200, 28) };
        foreach (var s in Styles) _burnStyle.Items.Add(s.Name);
        _burnStyle.SelectedIndex = Math.Max(0, Array.FindIndex(Styles, s => s.Style == settings.BurnStyle));
        _burnStyle.SelectedIndexChanged += (_, _) => OnChanged();
        Controls.Add(_burnStyle);
        y += 36;

        Controls.Add(new Label { Text = "Duración", Location = new Point(18, y + 6), AutoSize = true });
        _burnDur = new TrackBar
        {
            Minimum = (int)(Settings.MinBurn * 10), Maximum = (int)(Settings.MaxBurn * 10),
            SmallChange = 1, LargeChange = 5, TickFrequency = 4,
            Value = (int)Math.Round(settings.BurnDuration * 10),
            Location = new Point(104, y), Size = new Size(230, 45),
        };
        _burnDur.ValueChanged += (_, _) => OnChanged();
        Controls.Add(_burnDur);
        _burnDurValue = ValueLabel(y + 4);
        y += 50;

        // ---------------- Actualizaciones
        Section("Actualizaciones", ref y);
        _updates = Check("Buscar actualizaciones automáticamente", settings.CheckUpdates, ref y);

        // ---------------- botones
        y += 14;
        Controls.Add(new Label
        {
            Text = $"Versión {Updater.Current.ToString(3)}", ForeColor = Color.DimGray,
            Location = new Point(18, y + 6), AutoSize = true,
        });
        var save = new Button { Text = "Guardar", Location = new Point(222, y), Size = new Size(90, 30) };
        var cancel = new Button { Text = "Cancelar", Location = new Point(318, y), Size = new Size(90, 30) };
        // La ventana no es modal, así que hay que cerrarla a mano.
        save.Click += (_, _) => { DialogResult = DialogResult.OK; Close(); };
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        AcceptButton = save;
        CancelButton = cancel;
        Controls.Add(save);
        Controls.Add(cancel);

        ClientSize = new Size(420, y + 46);
        UpdateLabels();
        UpdateEnabled();
    }

    private void Section(string text, ref int y)
    {
        Controls.Add(new Label
        {
            Text = text, Font = new Font("Segoe UI Semibold", 11f),
            Location = new Point(16, y), AutoSize = true,
        });
        y += 32;
    }

    private Label ValueLabel(int y)
    {
        var l = new Label { TextAlign = ContentAlignment.MiddleRight, Location = new Point(330, y), Size = new Size(78, 22) };
        Controls.Add(l);
        return l;
    }

    private void Hint(string text, int x, int y) =>
        Controls.Add(new Label { Text = text, ForeColor = Color.DimGray, Location = new Point(x, y), AutoSize = true });

    private CheckBox Check(string text, bool value, ref int y)
    {
        var c = new CheckBox { Text = text, Checked = value, Location = new Point(18, y), AutoSize = true };
        c.CheckedChanged += (_, _) => OnChanged();
        Controls.Add(c);
        y += 30;
        return c;
    }

    private void OnChanged()
    {
        _settings.Density = _density.Value / 100f;
        _settings.NaturalVariation = _variation.Checked;
        _settings.PlowEnabled = _plow.Checked;
        _settings.CatEnabled = _cat.Checked;
        _settings.MonkeysEnabled = _monkeys.Checked;
        _settings.UfoEnabled = _ufo.Checked;
        _settings.DragEnabled = _drag.Checked;
        _settings.BurnEnabled = _burn.Checked;
        _settings.BurnStyle = Styles[Math.Max(0, _burnStyle.SelectedIndex)].Style;
        _settings.BurnDuration = _burnDur.Value / 10f;
        _settings.CheckUpdates = _updates.Checked;
        UpdateLabels();
        UpdateEnabled();
        _apply(); // en vivo
    }

    private void UpdateLabels()
    {
        _densityValue.Text = $"{_density.Value} %";
        _burnDurValue.Text = $"{_burnDur.Value / 10f:0.0} s";
    }

    private void UpdateEnabled() => _burnStyle.Enabled = _burnDur.Enabled = _burn.Checked;

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (DialogResult == DialogResult.OK)
        {
            _settings.Save();
        }
        else
        {
            var orig = System.Text.Json.JsonSerializer.Deserialize<Settings>(_original);
            _settings.Density = orig.Density;
            _settings.NaturalVariation = orig.NaturalVariation;
            _settings.PlowEnabled = orig.PlowEnabled;
            _settings.CatEnabled = orig.CatEnabled;
            _settings.MonkeysEnabled = orig.MonkeysEnabled;
            _settings.UfoEnabled = orig.UfoEnabled;
            _settings.DragEnabled = orig.DragEnabled;
            _settings.BurnEnabled = orig.BurnEnabled;
            _settings.BurnStyle = orig.BurnStyle;
            _settings.BurnDuration = orig.BurnDuration;
            _settings.CheckUpdates = orig.CheckUpdates;
            _apply();
        }
        base.OnFormClosed(e);
    }
}
