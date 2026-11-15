namespace FanControl.Service;

/// <param name="SettingsFile">Our settings (JSON).</param>
/// <param name="ConfigDirectories">Searched in order; the first directory containing a config id wins.</param>
/// <param name="NbfcSettingsFile">NBFC's settings, imported on first run if present.</param>
/// <param name="CurvesDirectory">User fan curves (JSON), one file per config id.</param>
/// <param name="SensorDirectories">EC temperature registers per config id (JSON), searched in order; none: LHM only.</param>
internal sealed record ServicePaths(string SettingsFile, string[] ConfigDirectories, string? NbfcSettingsFile, string CurvesDirectory,
    string[]? SensorDirectories = null)
{
    public static ServicePaths Default
    {
        get
        {
            string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            string programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            string dataDir = Path.Combine(programData, "nbfc-win");
            return new ServicePaths(
                SettingsFile: Path.Combine(dataDir, "settings.json"),
                ConfigDirectories:
                [
                    // User configs, then NBFC's (possibly edited by the user, so they beat our
                    // stock copies), then the configs bundled with the install.
                    Path.Combine(dataDir, "Configs"),
                    Path.Combine(programFilesX86, "NoteBook FanControl", "Configs"),
                    Path.Combine(AppContext.BaseDirectory, "Configs"),
                ],
                NbfcSettingsFile: Path.Combine(programData, "NbfcService", "NbfcServiceSettings.xml"),
                CurvesDirectory: Path.Combine(dataDir, "Curves"),
                SensorDirectories: [Path.Combine(dataDir, "Sensors"), Path.Combine(AppContext.BaseDirectory, "Sensors")]);
        }
    }
}
