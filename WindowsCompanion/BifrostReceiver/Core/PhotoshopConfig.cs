using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace BifrostReceiver.Core;

public sealed record PhotoshopConfigResult(
    bool PhotoshopSettingsFound,
    bool ForcesWinTab,
    string Message,
    string? ConfigPath);

/// <summary>
/// Photoshop uses Windows Ink by default on Windows 10/11. Adobe's optional
/// extension switch "UseSystemStylus 0" in PSUserConfig.txt forces the legacy
/// WinTab path, which bypasses synthetic Windows Ink pens. This check only
/// reports the configuration; it never modifies Photoshop's files.
/// </summary>
public static class PhotoshopConfig
{
    private static readonly Regex WinTabOverride = new(
        @"^\s*UseSystemStylus\s+0\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static PhotoshopConfigResult Check()
    {
        string adobeRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Adobe");

        if (!Directory.Exists(adobeRoot))
        {
            return new PhotoshopConfigResult(
                PhotoshopSettingsFound: false,
                ForcesWinTab: false,
                Message: "未检测到 Adobe 设置目录，无法检查 Photoshop 输入方式。",
                ConfigPath: null);
        }

        string[] productDirs;
        try
        {
            productDirs = Directory.GetDirectories(adobeRoot, "Adobe Photoshop *");
        }
        catch (Exception ex)
        {
            return new PhotoshopConfigResult(
                false,
                false,
                $"读取 Photoshop 设置目录失败: {ex.Message}",
                null);
        }

        if (productDirs.Length == 0)
        {
            return new PhotoshopConfigResult(
                PhotoshopSettingsFound: false,
                ForcesWinTab: false,
                Message: "未检测到 Photoshop 设置目录；如已安装 PS，请确认以当前 Windows 用户运行。",
                ConfigPath: null);
        }

        var configPaths = new List<string>();
        foreach (string productDir in productDirs)
        {
            try
            {
                foreach (string path in Directory.EnumerateFiles(
                             productDir,
                             "PSUserConfig.txt",
                             SearchOption.AllDirectories))
                {
                    configPaths.Add(path);
                }
            }
            catch
            {
                // Ignore one unreadable version folder and keep checking others.
            }
        }

        if (configPaths.Count == 0)
        {
            return new PhotoshopConfigResult(
                true,
                false,
                "未发现 PSUserConfig.txt；Photoshop 默认使用 Windows Ink。",
                null);
        }

        foreach (string path in configPaths)
        {
            try
            {
                foreach (string line in File.ReadLines(path))
                {
                    if (WinTabOverride.IsMatch(line))
                    {
                        return new PhotoshopConfigResult(
                            true,
                            true,
                            "检测到 PSUserConfig.txt 设置了 UseSystemStylus 0：Photoshop 被强制使用 WinTab，" +
                            "接收端的 Windows Ink 笔数据不会生效。请删除该行（或改为 UseSystemStylus 1）并重启 Photoshop。",
                            path);
                    }
                }
            }
            catch
            {
                // A malformed or locked config is not proof of a WinTab override.
            }
        }

        return new PhotoshopConfigResult(
            true,
            false,
            "PSUserConfig.txt 存在，但未设置 UseSystemStylus 0；Photoshop 应使用 Windows Ink。",
            configPaths[0]);
    }
}
