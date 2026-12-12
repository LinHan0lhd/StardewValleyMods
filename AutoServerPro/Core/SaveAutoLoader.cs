using System;
using System.IO;
using System.Linq;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
using AutoServerPro.Models;

namespace AutoServerPro.Core;

public class SaveAutoLoader
{
    private readonly IMonitor _monitor;
    private ModConfig _config;
    private readonly SavePathManager _pathManager;

    public string? CurrentSaveName { get; private set; }

    public SaveAutoLoader(IMonitor monitor, ModConfig config, SavePathManager pathManager)
    {
        _monitor = monitor;
        _config = config;
        _pathManager = pathManager;
    }

    public void UpdateConfig(ModConfig config) => _config = config;

    public bool AutoLoadSave()
    {
        string? saveName = !string.IsNullOrWhiteSpace(_config.NewSaveName)
            ? _config.NewSaveName
            : GetLatestSave();

        if (string.IsNullOrEmpty(saveName))
        {
            _monitor.Log("未找到存档", LogLevel.Trace);
            return false;
        }

        string src = DetermineLoadSource(saveName);
        if (TryLoadFromSource(saveName, src))
        {
            Game1.multiplayerMode = 2;
            return true;
        }

        // 临时存档可能是强杀进程留下的半成品 失败就回退正式存档
        if (src == "TempSaves")
        {
            _monitor.Log("临时存档不可用 回退到正式存档 Saves...", LogLevel.Warn);
            if (TryLoadFromSource(saveName, "Saves"))
            {
                Game1.multiplayerMode = 2;
                return true;
            }
        }

        // 返回 true 阻止自动创建新档 避免覆盖还能修复的存档
        _monitor.Log($"存档 {saveName} 两个目录都无法加载 请检查存档文件", LogLevel.Error);
        return true;
    }

    private bool TryLoadFromSource(string saveName, string src)
    {
        if (src == "TempSaves")
            _pathManager.RedirectSavesToTemp();
        else
            _pathManager.RedirectSavesToOriginal();

        _monitor.Log($"存档目录：{src}", LogLevel.Info);
        string dir = Path.Combine(_pathManager.CurrentSavesPath, saveName);
        if (!Directory.Exists(dir))
        {
            _monitor.Log($"存档目录不存在：{dir}", LogLevel.Warn);
            return false;
        }

        // 先验证存档能读 再交给游戏加载 避免静默失败退回标题
        string error;
        SaveGame data;
        try
        {
            data = SaveGame.TryReadSaveFileWithFallback(saveName, out error, out _);
        }
        catch (Exception ex)
        {
            data = null;
            error = ex.Message;
        }
        if (data == null)
        {
            _monitor.Log($"存档校验失败（{src}/{saveName}）：{error}", LogLevel.Warn);
            return false;
        }

        LoadSave(saveName);
        return true;
    }

    private string? GetLatestSave()
    {
        if (Directory.Exists(_pathManager.SavesRootPath))
        {
            var dirs = Directory.GetDirectories(_pathManager.SavesRootPath)
                .OrderByDescending(d => Directory.GetLastWriteTime(d))
                .ToList();

            if (dirs.Count > 0)
            {
                string name = Path.GetFileName(dirs[0]);
                string tempDir = Path.Combine(_pathManager.TempSavesRootPath, name);
                if (Directory.Exists(tempDir) && Directory.GetLastWriteTime(tempDir) > Directory.GetLastWriteTime(dirs[0]))
                    return name;
                return name;
            }
        }

        if (Directory.Exists(_pathManager.TempSavesRootPath))
        {
            var dirs = Directory.GetDirectories(_pathManager.TempSavesRootPath)
                .OrderByDescending(d => Directory.GetLastWriteTime(d))
                .ToList();
            if (dirs.Count > 0) return Path.GetFileName(dirs[0]);
        }

        return null;
    }

    private void LoadSave(string saveName)
    {
        string path = Path.Combine(_pathManager.CurrentSavesPath, saveName);
        if (!Directory.Exists(path))
        {
            _monitor.Log($"存档 {saveName} 不存在", LogLevel.Warn);
            return;
        }

        try
        {
            SaveGame.Load(saveName);
            CurrentSaveName = saveName;
            if (Game1.activeClickableMenu is TitleMenu menu)
                menu.exitThisMenu(false);
            _monitor.Log($"存档 {saveName} 校验通过 开始加载", LogLevel.Info);
        }
        catch (Exception ex)
        {
            _monitor.Log($"加载存档失败：{ex.Message}", LogLevel.Error);
        }
    }

    private string DetermineLoadSource(string saveName)
    {
        string savesDir = Path.Combine(_pathManager.SavesRootPath, saveName);
        string tempDir = Path.Combine(_pathManager.TempSavesRootPath, saveName);
        bool hasSaves = Directory.Exists(savesDir);
        bool hasTemp = Directory.Exists(tempDir);

        if (!hasTemp) return "Saves";
        if (!hasSaves) return "TempSaves";

        var savesTime = GetDirectoryLatestTime(savesDir);
        var tempTime = GetDirectoryLatestTime(tempDir);
        if (!savesTime.HasValue) return "TempSaves";
        if (!tempTime.HasValue) return "Saves";
        return savesTime.Value >= tempTime.Value ? "Saves" : "TempSaves";
    }

    private DateTime? GetDirectoryLatestTime(string dirPath)
    {
        if (!Directory.Exists(dirPath)) return null;
        try
        {
            var files = Directory.GetFiles(dirPath, "*", SearchOption.AllDirectories);
            if (files.Length == 0) return null;
            DateTime latest = DateTime.MinValue;
            foreach (var f in files)
            {
                var t = File.GetLastWriteTime(f);
                if (t > latest) latest = t;
            }
            return latest;
        }
        catch { return null; }
    }
}
