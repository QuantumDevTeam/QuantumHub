// #<UNRV>
namespace QuantumHub.Mobile.App;

/// <summary>Плитка пульта, как её прислал плагин на ПК. Описание полей — в контрактах хаба, QuantumHub.Contracts.Mobile.</summary>
internal sealed record PanelTile(string Id, string Caption, string? Value, string? Detail, string Tone = "normal", bool Enabled = true, string Size = "half",
    string Kind = "button", string? Image = null, bool Checked = false, double Number = 0, double Min = 0, double Max = 100, string? Unit = null,
    List<PanelOption>? Options = null, string? Hint = null, double PositionSec = 0, double DurationSec = 0, bool Playing = false, bool? Widget = null);
