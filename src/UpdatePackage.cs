using System.Diagnostics;
using System.IO.Compression;

namespace AirPodsTray;

/// <summary>只更換發行包中的六份檔案。暫存及備份均在同一磁碟，設定和其他檔案不參與更換。</summary>
internal sealed class UpdatePackage : IDisposable
{
    private const string App = "AirPodsTray.exe";
    private static readonly string[] Files =
    [
        "LICENSE", "licenses/dotnet-LICENSE.txt", "licenses/dotnet-THIRD-PARTY-NOTICES.txt",
        "licenses/windowsdesktop-LICENSE.txt", "licenses/third-party.md", App
    ];
    private readonly string _root;
    private readonly string _stage;
    private readonly string _id;
    private bool _preserve;
    private UpdatePackage(string root, string? id = null)
    {
        _id = id ?? Guid.NewGuid().ToString("N");
        _root = Path.TrimEndingDirectorySeparator(root);
        _stage = StageFolder(root, _id);
    }

    private static string StageFolder(string root, string id) => Path.Combine(root, ".AirPodsTray-" + id);
    private string Staged(string name) => Path.Combine(_stage, name);
    private string Target(string name) => Path.Combine(_root, name);
    private string Backup(string name) => Staged("old-" + Path.GetFileName(name));

    internal static async Task<UpdatePackage> PrepareAsync(Stream stream, string directory,
        Version version, CancellationToken token)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        var wanted = new HashSet<string>(Files.Select(x => "AirPodsTray/" + x), StringComparer.Ordinal);
        var directories = new HashSet<string>(["AirPodsTray/", "AirPodsTray/licenses/"], StringComparer.Ordinal);
        foreach (var entry in zip.Entries)
        {
            token.ThrowIfCancellationRequested();
            if (directories.Remove(entry.FullName) && entry.Length == 0) continue;
            if (!wanted.Remove(entry.FullName) || entry.Length <= 0 ||
                entry.Length > (entry.FullName == "AirPodsTray/" + App ? 128L : 8L) * 1024 * 1024 ||
                ((entry.ExternalAttributes >> 16) & 0xf000) == 0xa000 ||
                (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("更新包內含非預期的檔案。");
        }
        if (wanted.Count != 0) throw new InvalidDataException("更新包缺少必要檔案。");
        var package = new UpdatePackage(directory);
        package.CheckDestination();
        if (Path.Exists(package._stage)) throw new IOException("暫存資料夾已存在。");
        try
        {
            Directory.CreateDirectory(package.Staged("licenses"));
            foreach (var name in Files)
            {
                var entry = zip.GetEntry("AirPodsTray/" + name)!;
                await using var source = entry.Open();
                await using var output = new FileStream(package.Staged(name), FileMode.CreateNew, FileAccess.Write,
                    FileShare.None, 81920, FileOptions.Asynchronous);
                await source.CopyToAsync(output, token).ConfigureAwait(false);
                if (output.Length != entry.Length) throw new InvalidDataException("解壓縮的檔案不完整。");
            }
            var info = FileVersionInfo.GetVersionInfo(package.Staged(App));
            if (info.ProductName != "AirPodsTray" || info.ProductVersion?.Split('+')[0] != version.ToString())
                throw new InvalidDataException("程式名稱或版本與發行資訊不符。");
            return package;
        }
        catch { package.Dispose(); throw; }
    }

    private void CheckDestination()
    {
        if (!File.Exists(Target(App))) throw new IOException("找不到原版程式。");
        foreach (var name in Files.Append("licenses"))
        {
            var path = Target(name);
            if (Path.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("更新目的地不可為連結。");
        }
    }

    // 單檔程式需按原路徑延遲載入組件。從另一份現有 EXE 執行安裝，原版退出後才可換檔。
    private const string Helper = "AirPodsTray.Update.exe";
    internal void StartInstaller()
    {
        if (!string.Equals(Environment.ProcessPath, Target(App), StringComparison.OrdinalIgnoreCase))
            throw new IOException("目前執行檔不是待更新的免安裝版。");
        File.Copy(Target(App), Staged(Helper));
        UpdateRestart.StartAndWait(Staged(Helper), _id, installer: true);
        _preserve = true; // 從這裡開始由更新程序接管暫存目錄。
    }

    // 不從命令列接受路徑。必須由同一目錄的原版發動，確認本次握手完成才進行任何更換。
    internal static UpdatePackage? WaitForParent(string id, string processId)
    {
        if (!Guid.TryParseExact(id, "N", out _) || !int.TryParse(processId, out int pid)) return null;
        var stage = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        var parent = Directory.GetParent(stage);
        if (parent == null) return null;
        var package = new UpdatePackage(parent.FullName, id);
        if (!string.Equals(Environment.ProcessPath, package.Staged(Helper), StringComparison.OrdinalIgnoreCase) ||
            File.GetAttributes(stage).HasFlag(FileAttributes.ReparsePoint)) return null;
        try
        {
            using var old = Process.GetProcessById(pid);
            if (!string.Equals(old.MainModule?.FileName, package.Target(App), StringComparison.OrdinalIgnoreCase) ||
                !UpdateRestart.Signal(id)) return null;
            if (!old.WaitForExit(30000)) return null;
            return package;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    internal void RestartPrevious() => UpdateRestart.StartAndWait(Target(App), _id, restored: true);

    // 新版建立系統匣後才丟棄備份。
    internal void Install(Action<string, string> start)
    {
        var changes = new Stack<(string Name, bool Existed)>();
        try
        {
            CheckDestination();
            Directory.CreateDirectory(Target("licenses"));
            foreach (var name in Files)
            {
                var existed = File.Exists(Target(name));
                if (existed) File.Move(Target(name), Backup(name));
                changes.Push((name, existed));
                File.Move(Staged(name), Target(name));
            }
            start(Target(App), _id);
        }
        catch (Exception error)
        {
            var errors = new List<Exception> { error };
            while (changes.TryPop(out var change))
            {
                try
                {
                    if (change.Existed) File.Move(Backup(change.Name), Target(change.Name), overwrite: true);
                    else File.Delete(Target(change.Name));
                }
                catch (Exception rollback) { _preserve = true; errors.Add(rollback); }
            }
            if (_preserve)
                throw new AggregateException($"舊版檔案保存在 {_stage}，請先檢查再重新啟動。", errors);
            throw;
        }
    }

    public void Dispose()
    {
        if (_preserve) return;
        foreach (var name in Files)
        {
            TryRemove(Staged(name));
            TryRemove(Backup(name));
        }
        TryRemove(Staged(Helper));
        TryRemove(Staged("licenses"), folder: true);
        TryRemove(_stage, folder: true);
    }

    // 等更新程序退出後，只清理這次的輔助 EXE 和空目錄。
    internal static async Task CleanupAfterRestartAsync(string id)
    {
        var folder = StageFolder(AppContext.BaseDirectory, id);
        for (var i = 0; i < 8; i++)
        {
            await Task.Delay(1500).ConfigureAwait(false);
            if (!Directory.Exists(folder)) break;
            try
            {
                if (File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint)) break;
                TryRemove(Path.Combine(folder, Helper));
                TryRemove(folder, folder: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { break; }
        }
    }

    private static void TryRemove(string path, bool folder = false)
    {
        try
        {
            if (folder) Directory.Delete(path, recursive: false);
            else File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
