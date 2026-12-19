// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// IDialogService 的 Avalonia 实现：文件选择用 StorageProvider，定位用平台默认打开方式。
// 2.0.0：文件选择标题走本地化；新增「关于」对话框（延迟创建，避免启动即构造更新检查器）。

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using RePKG.Gui.Views;
using RePKG.Shared.Localization;
using RePKG.Shared.Settings;

namespace RePKG.Gui.Services
{
    public sealed class StorageDialogService : IDialogService
    {
        private readonly Window _owner;
        private readonly ILocalizer _localizer;
        private readonly SettingsStore _settings;

        public StorageDialogService(Window owner, ILocalizer localizer, SettingsStore? settings = null)
        {
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
            _localizer = localizer ?? throw new ArgumentNullException(nameof(localizer));
            _settings = settings ?? SettingsStore.InMemory();
        }

        public async Task<IReadOnlyList<string>> PickPackagesAsync()
        {
            var files = await _owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = _localizer.Get("gui.dialog.pickPackages"),
                AllowMultiple = true,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("Wallpaper Engine pkg") { Patterns = new[] {"*.pkg"} },
                    new FilePickerFileType(_localizer.Get("gui.dialog.allFiles")) { Patterns = new[] {"*"} }
                }
            }).ConfigureAwait(true);

            var result = new List<string>(files.Count);

            foreach (var file in files)
            {
                var path = file.TryGetLocalPath();

                if (!string.IsNullOrEmpty(path))
                    result.Add(path);
            }

            return result;
        }

        public async Task<IReadOnlyList<string>> PickFilesAsync(string title, IReadOnlyList<string> patterns, bool allowMultiple = true)
        {
            var files = await _owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = allowMultiple,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType(title) { Patterns = patterns }
                }
            }).ConfigureAwait(true);

            var result = new List<string>(files.Count);

            foreach (var file in files)
            {
                var path = file.TryGetLocalPath();

                if (!string.IsNullOrEmpty(path))
                    result.Add(path);
            }

            return result;
        }

        public async Task<string?> PickFolderAsync(string title)
        {
            var folders = await _owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = title,
                AllowMultiple = false
            }).ConfigureAwait(true);

            if (folders.Count == 0)
                return null;

            return folders[0].TryGetLocalPath();
        }

        public async Task<PackageConflictChoice> ResolvePackageConflictAsync(string proposedName, string existingDirectory)
        {
            var choice = PackageConflictChoice.NewFolder;

            var message = new TextBlock
            {
                Text = existingDirectory,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(16)
            };

            var overwrite = new Button
            {
                Content = _localizer.Get("gui.unpack.conflict.overwrite"),
                MinWidth = 96,
                Margin = new Thickness(4, 0, 4, 0)
            };

            var newFolder = new Button
            {
                Content = _localizer.Get("gui.unpack.conflict.newFolder"),
                MinWidth = 96,
                Margin = new Thickness(4, 0, 4, 0),
                IsDefault = true
            };

            var cancel = new Button
            {
                Content = _localizer.Get("gui.unpack.conflict.cancel"),
                MinWidth = 96,
                Margin = new Thickness(4, 0, 4, 0)
            };

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 4, 0, 12)
            };

            buttons.Children.Add(overwrite);
            buttons.Children.Add(newFolder);
            buttons.Children.Add(cancel);

            var body = new ScrollViewer
            {
                Height = 150,
                Content = message,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };

            var panel = new DockPanel();
            DockPanel.SetDock(buttons, Dock.Bottom);
            panel.Children.Add(buttons);
            panel.Children.Add(body);

            var window = new Window
            {
                Icon = BrandAssets.Icon,
                Title = _localizer.Format("gui.unpack.conflict.title", proposedName),
                Width = 460,
                SizeToContent = SizeToContent.Height,
                CanResize = false,
                Content = panel
            };

            overwrite.Click += (_, _) =>
            {
                choice = PackageConflictChoice.Overwrite;
                window.Close();
            };

            newFolder.Click += (_, _) =>
            {
                choice = PackageConflictChoice.NewFolder;
                window.Close();
            };

            cancel.Click += (_, _) =>
            {
                choice = PackageConflictChoice.Cancel;
                window.Close();
            };

            if (!_owner.IsVisible)
                return PackageConflictChoice.NewFolder;

            await window.ShowDialog(_owner).ConfigureAwait(true);

            return choice;
        }

        public async Task<string?> PickSaveFileAsync(string suggestedFileName, string extension)
        {
            if (!_owner.IsVisible)
                return null;

            var file = await _owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = suggestedFileName,
                SuggestedFileName = suggestedFileName,
                DefaultExtension = extension.TrimStart('.'),
                FileTypeChoices = new[]
                {
                    new FilePickerFileType(extension.TrimStart('.').ToUpperInvariant())
                    {
                        Patterns = new[] { "*" + (extension.StartsWith('.') ? extension : "." + extension) }
                    }
                }
            }).ConfigureAwait(true);

            return file?.TryGetLocalPath();
        }

        public async Task SetClipboardTextAsync(string text)
        {
            var clipboard = _owner.Clipboard;

            if (clipboard == null)
                return;

            await clipboard.SetTextAsync(text ?? string.Empty).ConfigureAwait(true);
        }

        public async Task ShowHardwareCheckAsync(string? outputDirectory = null)
        {
            if (!_owner.IsVisible)
                return;

            var window = new HardwareCheckWindow(_localizer, outputDirectory);

            await window.ShowDialog(_owner).ConfigureAwait(true);
        }

        public async Task<bool> ConfirmCompatibilityModeAsync()
        {
            var confirmed = false;

            var body = new TextBlock
            {
                Text = _localizer.Get("gui.convert.compatMode.confirmBody"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(16)
            };

            var yes = new Button
            {
                Content = _localizer.Get("gui.common.yes"),
                MinWidth = 96,
                Margin = new Thickness(4, 0, 4, 0)
            };

            var no = new Button
            {
                Content = _localizer.Get("gui.common.no"),
                MinWidth = 96,
                Margin = new Thickness(4, 0, 4, 0),
                IsDefault = true
            };

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 4, 0, 12)
            };

            buttons.Children.Add(yes);
            buttons.Children.Add(no);

            var panel = new DockPanel();
            DockPanel.SetDock(buttons, Dock.Bottom);
            panel.Children.Add(buttons);
            panel.Children.Add(new ScrollViewer
            {
                Height = 170,
                Content = body,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            });

            var window = new Window
            {
                Icon = BrandAssets.Icon,
                Title = _localizer.Get("gui.convert.compatMode.confirmTitle"),
                Width = 480,
                SizeToContent = SizeToContent.Height,
                CanResize = false,
                Content = panel
            };

            yes.Click += (_, _) =>
            {
                confirmed = true;
                window.Close();
            };

            no.Click += (_, _) =>
            {
                confirmed = false;
                window.Close();
            };

            if (!_owner.IsVisible)
                return false;

            await window.ShowDialog(_owner).ConfigureAwait(true);

            return confirmed;
        }

        public Task OpenExternalAsync(string url)
        {
            try
            {
                // P0-3：本地文件（独立预览或已导出的视频）用系统默认程序打开，等同双击。
                if (!string.IsNullOrWhiteSpace(url) && File.Exists(url))
                {
                    Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

                    return Task.CompletedTask;
                }

                if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
                    return _owner.Launcher.LaunchUriAsync(uri);
            }
            catch
            {
                // 打不开浏览器不影响其他功能
            }

            return Task.CompletedTask;
        }

        /// <summary>
        /// 第六轮：设置文件专用打开通道。Windows 优先 notepad.exe（几乎每台机器都有），
        /// 失败再退回 shell 默认关联；仍失败返回 false，由界面给出可见提示。
        /// </summary>
        public Task<bool> OpenTextFileAsync(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return Task.FromResult(false);

            try
            {
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                {
                    Process.Start(new ProcessStartInfo("notepad.exe", $"\"{path}\"") { UseShellExecute = true });

                    return Task.FromResult(true);
                }

                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });

                return Task.FromResult(true);
            }
            catch (Exception)
            {
                // 记事本被裁剪或权限受限时再试一次系统关联。
            }

            try
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });

                return Task.FromResult(true);
            }
            catch (Exception)
            {
                return Task.FromResult(false);
            }
        }

        public void RevealInFileManager(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path))
                    return;

                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                {
                    // 目录用 explorer 打开；文件用 /select 定位
                    if (Directory.Exists(path))
                        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
                    else if (File.Exists(path))
                        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
                }
                else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                {
                    Process.Start(new ProcessStartInfo("open", Directory.Exists(path) ? $"\"{path}\"" : $"-R \"{path}\"")
                    {
                        UseShellExecute = false
                    });
                }
                else
                {
                    var target = Directory.Exists(path) ? path : Path.GetDirectoryName(path) ?? path;
                    Process.Start(new ProcessStartInfo("xdg-open", $"\"{target}\"") { UseShellExecute = false });
                }
            }
            catch
            {
                // 定位失败不影响导出
            }
        }
    }
}
