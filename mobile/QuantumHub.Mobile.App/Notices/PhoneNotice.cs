// #<UNRV>
namespace QuantumHub.Mobile.App;

/// <summary>Уведомление, как его прислал плагин на ПК. Описание полей — в контрактах хаба, QuantumHub.Contracts.Mobile.</summary>
internal sealed record PhoneNotice(string Id, string Title, string? Text = null, string? ImageBase64 = null, List<PhoneNoticeAction>? Actions = null,
    double? Progress = null, bool Ongoing = false, bool Silent = false, PhoneNoticeMedia? Media = null);
