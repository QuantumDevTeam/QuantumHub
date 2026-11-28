using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using QuantumHub.Mobile.Protocol;

namespace QuantumHub.Plugin.Mobile;

/// <summary>Сопряжённый телефон, как его помнит хаб.</summary>
/// <param name="Id">Id телефона.</param>
/// <param name="Name">Имя.</param>
/// <param name="Model">Модель.</param>
/// <param name="TokenHash">Хеш секрета: сам секрет хаб не хранит.</param>
/// <param name="PairedAt">Когда сопряжён.</param>
/// <param name="LastSeen">Когда был в сети.</param>
public sealed record StoredDevice(string Id, string Name, string Model, byte[] TokenHash, DateTimeOffset PairedAt, DateTimeOffset? LastSeen);

/// <summary>Список сопряжённых телефонов в devices.json.</summary>
public sealed class DeviceStore
{
    private readonly string _path;
    private readonly Lock _gate = new();
    private Dictionary<string, StoredDevice> _devices;

    /// <summary>Читает список из папки данных.</summary>
    /// <param name="dataDir">Папка.</param>
    public DeviceStore(string dataDir)
    {
        _path = Path.Combine(dataDir, "devices.json");
        _devices = Load(_path);
    }

    /// <summary>Все телефоны.</summary>
    public IReadOnlyList<StoredDevice> All
    {
        get
        {
            lock (_gate) return _devices.Values.OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
    }

    /// <summary>Ищет телефон.</summary>
    /// <param name="id">Id.</param>
    public StoredDevice? Find(string id)
    {
        lock (_gate) return _devices.GetValueOrDefault(id);
    }

    /// <summary>Добавляет или заменяет телефон.</summary>
    /// <param name="device">Телефон.</param>
    public void Save(StoredDevice device)
    {
        lock (_gate)
        {
            _devices[device.Id] = device;
            Flush();
        }
    }

    /// <summary>Забывает телефон.</summary>
    /// <param name="id">Id.</param>
    /// <returns>Был ли такой.</returns>
    public bool Remove(string id)
    {
        lock (_gate)
        {
            if (!_devices.Remove(id)) return false;
            Flush();
            return true;
        }
    }

    private void Flush()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(_devices.Values.ToList(), LinkJson.Options));
        File.Move(temp, _path, true);
    }

    private static Dictionary<string, StoredDevice> Load(string path)
    {
        try
        {
            var list = JsonSerializer.Deserialize<List<StoredDevice>>(File.ReadAllBytes(path), LinkJson.Options) ?? [];
            return list.ToDictionary(d => d.Id);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}

/// <summary>Кто такой хаб для телефонов: id и сертификат. Живут в папке данных и не меняются, иначе сопряжение слетит.</summary>
public sealed class HubIdentity : IDisposable
{
    private HubIdentity(string id, X509Certificate2 certificate)
    {
        Id = id;
        Certificate = certificate;
        Fingerprint = LinkSecurity.Fingerprint(certificate);
    }

    /// <summary>Id хаба.</summary>
    public string Id { get; }

    /// <summary>Сертификат с закрытым ключом.</summary>
    public X509Certificate2 Certificate { get; }

    /// <summary>Отпечаток сертификата.</summary>
    public byte[] Fingerprint { get; }

    /// <summary>Читает или создаёт.</summary>
    /// <param name="dataDir">Папка данных.</param>
    /// <param name="name">Имя для нового сертификата.</param>
    public static HubIdentity LoadOrCreate(string dataDir, string name)
    {
        Directory.CreateDirectory(dataDir);
        var idPath = Path.Combine(dataDir, "hub-id.txt");
        var certPath = Path.Combine(dataDir, "hub.pfx");

        if (!File.Exists(idPath)) File.WriteAllText(idPath, Guid.NewGuid().ToString("N"));
        if (!File.Exists(certPath)) File.WriteAllBytes(certPath, LinkSecurity.CreateCertificate(name));

        // Без EphemeralKeySet: SChannel не умеет вести TLS на ключе, которого нет в хранилище.
        var certificate = X509CertificateLoader.LoadPkcs12(File.ReadAllBytes(certPath), null);
        return new HubIdentity(File.ReadAllText(idPath).Trim(), certificate);
    }

    /// <inheritdoc/>
    public void Dispose() => Certificate.Dispose();
}
