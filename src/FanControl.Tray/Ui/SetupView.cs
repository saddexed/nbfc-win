using FanControl.Core.Configuration;
using FanControl.Ipc;
using FanControl.Presentation;

namespace FanControl.Tray.Ui;

/// <summary>Set up a config: scan (EC Sensor Finder), a known (bundled) model, a blank one, or import NBFC / nbfc-win.</summary>
internal sealed class SetupView : PageView
{
    private readonly Func<IpcRequest, Task<IpcResponse?>> _send;
    private readonly Func<Task<string[]>> _listConfigs;
    private readonly Action<ConfigEditorModel> _openEditor;
    private readonly InfoBar _notice = new();
    private readonly FluentButton _scan = new("Scan", "\uE721");
    private readonly FluentDropDown _bundled = new() { Placeholder = "Choose a model" };
    private readonly FluentButton _use = new("Use");
    private readonly FluentButton _blank = new("Create");
    private readonly FluentButton _importNbfc = new("Import…");
    private readonly FluentButton _importBundle = new("Import…");

    public SetupView(Func<IpcRequest, Task<IpcResponse?>> send, Func<Task<string[]>> listConfigs, Action<ConfigEditorModel> openEditor)
    {
        _send = send;
        _listConfigs = listConfigs;
        _openEditor = openEditor;
        _bundled.Width = LogicalToDeviceUnits(190);

        var scanRow = new SettingRow("Scan this laptop", _scan);
        var card = new CardStack();
        card.AddRow(scanRow);
        card.AddRow(new SettingRow("Known model", _bundled, _use));
        var make = new CardStack();
        make.AddRow(new SettingRow("New config", _blank));
        make.AddRow(new SettingRow("Import NBFC config", _importNbfc));
        make.AddRow(new SettingRow("Import nbfc-win config", _importBundle));

        _notice.SetShown(false);
        AddRow(_notice);
        AddRow(card);
        AddRow(make);
        scanRow.SetShown(File.Exists(ConfigActions.FinderExecutable));

        _scan.Click += async (_, _) => await ScanAsync();
        _use.Click += async (_, _) => await UseBundledAsync();
        _blank.Click += (_, _) => _openEditor(ConfigEditorModel.Blank());
        _importNbfc.Click += (_, _) => Import("NBFC config (*.xml)|*.xml", ConfigBundle.FromNbfcXml);
        _importBundle.Click += (_, _) => Import($"nbfc-win config (*{ConfigBundle.FileExtension};*.json)|*{ConfigBundle.FileExtension};*.json", ConfigBundle.Read);
    }

    public override string Title => "Set up";

    public override int LogicalWidth => 460;

    public override async void OnDisplayed()
    {
        if (_bundled.Items.Count == 0)
            _bundled.SetItems(await _listConfigs());
    }

    /// <summary>Raised when a config was selected.</summary>
    public event EventHandler? Finished;

    [System.ComponentModel.Browsable(false), System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Action<string> ShowError { get; set; } = _ => { };

    private async Task ScanAsync()
    {
        using var finder = ConfigActions.StartFinderSetup();
        if (finder is null)
            return; // cancelled at the UAC prompt
        _scan.Enabled = false;
        _notice.Show(InfoSeverity.Informational, "EC Sensor Finder is open", "");
        try
        {
            await finder.WaitForExitAsync();
        }
        finally
        {
            _scan.Enabled = true;
            _notice.Dismiss();
        }
        // The finder selects the config it saved.
        if (await _send(new IpcRequest(Commands.Status)) is { Status.ConfigId: not null })
            Finished?.Invoke(this, EventArgs.Empty);
    }

    private async Task UseBundledAsync()
    {
        if (_bundled.SelectedItem is not { } id)
            return;
        if (await _send(new IpcRequest(Commands.SetConfig, ConfigId: id)) is { Ok: true })
            Finished?.Invoke(this, EventArgs.Empty);
    }

    private void Import(string filter, Func<string, ConfigBundle> read)
    {
        using var dialog = new OpenFileDialog { Filter = filter };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        try
        {
            _openEditor(new ConfigEditorModel(read(dialog.FileName), isNew: true));
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            ShowError(ex.Message);
        }
    }
}
