using System.IO;
using System.Text.Json;

namespace SoundManager.Windows;

internal sealed record SavedOutputDevice(string Id, string Name);

internal sealed class OutputDeviceStore(string path)
{
    // Keep the original Id and Name at the top level for rollback to a single-output build.
    private sealed record Selection(string Id, string Name, SavedOutputDevice[]? Additional);

    public SavedOutputDevice[] Load()
    {
        if (!File.Exists(path)) return [];
        var saved = JsonSerializer.Deserialize<Selection>(File.ReadAllText(path))
            ?? throw new JsonException("출력 장치 정보가 비어 있습니다.");
        SavedOutputDevice[] devices = [new(saved.Id, saved.Name), .. saved.Additional ?? []];
        Validate(devices);
        return devices;
    }

    private static void Validate(SavedOutputDevice[] devices)
    {
        if (devices.Length == 0 || devices.Any(d => d is null || string.IsNullOrWhiteSpace(d.Id)
                || d.Id.Contains('\0') || string.IsNullOrWhiteSpace(d.Name))
            || devices.DistinctBy(d => d.Id, StringComparer.OrdinalIgnoreCase).Count() != devices.Length)
            throw new JsonException("출력 장치 정보를 확인하세요.");
    }

    public void Save(SavedOutputDevice[] devices)
    {
        Validate(devices);
        var device = new Selection(devices[0].Id, devices[0].Name, devices[1..]);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string temporary = path + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(device));
            File.Move(temporary, path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
