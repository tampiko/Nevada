namespace Nevada;

/// <summary>
/// Ventana de configuración. Los cambios se aplican en vivo (ves la nieve cambiar mientras
/// mueves el control); "Guardar" los conserva y "Cancelar" regresa a como estaba.
/// </summary>
internal sealed class SettingsForm : Form
{
    private readonly Settings _settings;
    private readonly Action _apply;
    private readonly float _origDensity;
    private readonly bool _origVariation;

    private readonly TrackBar _density;
    private readonly Label _densityValue;
    private readonly CheckBox _variation;
    private readonly CheckBox _updates;
    private readonly CheckBox _plow;
    private readonly bool _origPlow;
    private readonly bool _origUpdates;

    public SettingsForm(Settings settings, Action apply)
    {
        _settings = settings;
        _apply = apply;
        _origDensity = settings.Density;
        _origVariation = settings.NaturalVariation;
        _origUpdates = settings.CheckUpdates;
        _origPlow = settings.PlowEnabled;

        Text = "Nevada · Configuración";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        ClientSize = new Size(420, 330);
        Font = new Font("Segoe UI", 9.5f);
        ShowInTaskbar = true;
        TopMost = true;

        var title = new Label
        {
            Text = "Cantidad de nieve",
            Font = new Font("Segoe UI Semibold", 11f),
            Location = new Point(18, 14),
            AutoSize = true,
        };

        _densityValue = new Label
        {
            TextAlign = ContentAlignment.MiddleRight,
            Location = new Point(300, 16),
            Size = new Size(102, 22),
        };

        _density = new TrackBar
        {
            Minimum = (int)(Settings.MinDensity * 100),
            Maximum = (int)(Settings.MaxDensity * 100),
            SmallChange = 5,
            LargeChange = 25,
            TickFrequency = 25,
            Value = (int)Math.Round(settings.Density * 100),
            Location = new Point(12, 44),
            Size = new Size(396, 45),
        };
        _density.ValueChanged += (_, _) => OnChanged();

        var lessLbl = new Label { Text = "Poquita", ForeColor = Color.DimGray, Location = new Point(18, 88), AutoSize = true };
        var moreLbl = new Label { Text = "Ventisca", ForeColor = Color.DimGray, Location = new Point(345, 88), AutoSize = true };

        // Atajos rápidos
        int x = 18;
        foreach (var (name, value) in new[] { ("Ligera", 0.5f), ("Normal", 1f), ("Mucha", 1.8f), ("Tormenta", 2.6f) })
        {
            var b = new Button { Text = name, Location = new Point(x, 116), Size = new Size(90, 28) };
            b.Click += (_, _) => _density.Value = (int)Math.Round(value * 100);
            Controls.Add(b);
            x += 97;
        }

        _variation = new CheckBox
        {
            Text = "Variación natural (la nevada sube y baja sola)",
            Checked = settings.NaturalVariation,
            Location = new Point(18, 158),
            AutoSize = true,
        };
        _variation.CheckedChanged += (_, _) => OnChanged();

        _plow = new CheckBox
        {
            Text = "Barredora (limpia el suelo cuando hay mucha nieve)",
            Checked = settings.PlowEnabled,
            Location = new Point(18, 186),
            AutoSize = true,
        };
        _plow.CheckedChanged += (_, _) => OnChanged();

        _updates = new CheckBox
        {
            Text = "Buscar actualizaciones automáticamente",
            Checked = settings.CheckUpdates,
            Location = new Point(18, 214),
            AutoSize = true,
        };
        _updates.CheckedChanged += (_, _) => _settings.CheckUpdates = _updates.Checked;

        var version = new Label
        {
            Text = $"Versión {Updater.Current.ToString(3)}",
            ForeColor = Color.DimGray,
            Location = new Point(18, 290),
            AutoSize = true,
        };

        var save = new Button { Text = "Guardar", Location = new Point(222, 284), Size = new Size(90, 30), DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancelar", Location = new Point(318, 284), Size = new Size(90, 30), DialogResult = DialogResult.Cancel };
        // La ventana no es modal, así que hay que cerrarla a mano.
        save.Click += (_, _) => { DialogResult = DialogResult.OK; Close(); };
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        AcceptButton = save;
        CancelButton = cancel;

        Controls.AddRange(new Control[] { title, _densityValue, _density, lessLbl, moreLbl, _variation, _plow, _updates, version, save, cancel });
        UpdateLabel();
    }

    private void OnChanged()
    {
        _settings.Density = _density.Value / 100f;
        _settings.NaturalVariation = _variation.Checked;
        _settings.PlowEnabled = _plow.Checked;
        UpdateLabel();
        _apply(); // en vivo
    }

    private void UpdateLabel() => _densityValue.Text = $"{_density.Value} %";

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (DialogResult == DialogResult.OK)
        {
            _settings.Save();
        }
        else
        {
            _settings.Density = _origDensity;
            _settings.NaturalVariation = _origVariation;
            _settings.CheckUpdates = _origUpdates;
            _settings.PlowEnabled = _origPlow;
            _apply();
        }
        base.OnFormClosed(e);
    }
}
