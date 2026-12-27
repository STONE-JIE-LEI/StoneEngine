using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using System.Numerics;
using ImGuiNET;
using Microsoft.VisualBasic.FileIO;
using StoneEngine.Core;

namespace StoneEngine.Editor.UI
{
    internal enum FileOperationKind
    {
        NewFolder,
        NewFile,
        Rename,
        Delete,
    }

    internal readonly record struct FileOperationResult(
        FileOperationKind Kind, string? OldPath, string? NewPath, bool IsDirectory);

    /// <summary>
    /// 文件/文件夹新建、重命名、删除（回收站）的模态对话框。
    /// 删除必须先经过确认；实际删除调用 <see cref="DeleteToRecycleBin"/>，不提供永久删除回退。
    /// </summary>
    internal sealed class FileOperationDialog
    {
        private enum Mode
        {
            None,
            NewFolder,
            NewFile,
            Rename,
            Delete,
        }

        private readonly string _popupId;
        private Mode _mode = Mode.None;
        private bool _openRequested;
        private string _parentDirectory = string.Empty;
        private string _targetPath = string.Empty;
        private string _rootBoundary = string.Empty;
        private string _nameBuffer = string.Empty;
        private string _error = string.Empty;
        private bool _deleteInProgress;
        private readonly ConcurrentQueue<(bool Ok, string Error, string Path, bool IsDirectory)> _deleteResults = new();

        public FileOperationDialog(string popupId)
        {
            _popupId = popupId;
        }

        /// <summary>操作成功后回调（此时弹窗已关闭）。</summary>
        public Action<FileOperationResult>? Completed { get; set; }

        private string PopupTitle
        {
            get
            {
                string title = _mode switch
                {
                    Mode.NewFolder => "新建文件夹",
                    Mode.NewFile => "新建文件",
                    Mode.Rename => "重命名",
                    Mode.Delete => "删除到回收站",
                    _ => "文件操作",
                };
                return title + "###" + _popupId;
            }
        }

        public void RequestNewFolder(string parentDirectory, string rootBoundary)
        {
            string name = UniqueName(parentDirectory, "新建文件夹", string.Empty, isDirectory: true);
            Prepare(Mode.NewFolder, parentDirectory, string.Empty, rootBoundary, name);
        }

        public void RequestNewFile(string parentDirectory, string rootBoundary)
        {
            string name = UniqueName(parentDirectory, "新建文件", ".txt", isDirectory: false);
            Prepare(Mode.NewFile, parentDirectory, string.Empty, rootBoundary, name);
        }

        public void RequestRename(string targetPath, string rootBoundary)
        {
            string parent = Path.GetDirectoryName(targetPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) ?? string.Empty;
            Prepare(Mode.Rename, parent, targetPath, rootBoundary, Path.GetFileName(targetPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)));
        }

        public void RequestDelete(string targetPath, string rootBoundary)
        {
            string parent = Path.GetDirectoryName(targetPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) ?? string.Empty;
            Prepare(Mode.Delete, parent, targetPath, rootBoundary, string.Empty);
        }

        private void Prepare(Mode mode, string parentDirectory, string targetPath, string rootBoundary, string name)
        {
            _mode = mode;
            _parentDirectory = parentDirectory;
            _targetPath = targetPath;
            _rootBoundary = rootBoundary;
            _nameBuffer = name;
            _error = string.Empty;
            _openRequested = true;
        }

        /// <summary>每帧在面板内容之后调用。</summary>
        public void Draw()
        {
            if (_mode == Mode.None) return;
            string title = PopupTitle;
            if (_openRequested)
            {
                ImGuiNET.ImGui.OpenPopup(title);
                _openRequested = false;
            }
            if (!ImGuiNET.ImGui.BeginPopupModal(title, ImGuiWindowFlags.AlwaysAutoResize)) return;
            try
            {
                DrawBody();
            }
            finally
            {
                ImGuiNET.ImGui.EndPopup();
            }
        }

        private void DrawBody()
        {
            // 异步回收站删除结果只在 modal 内收口：CloseAndComplete 里的 CloseCurrentPopup 必须在 popup 上下文内调用。
            if (_deleteInProgress) DrainDeleteResults();
            if (_mode == Mode.None) return;
            bool escape = ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.Escape, false);
            switch (_mode)
            {
                case Mode.NewFolder:
                case Mode.NewFile:
                {
                    bool isFolder = _mode == Mode.NewFolder;
                    ImGuiNET.ImGui.TextDisabled("位置：");
                    PushWrappedText(_parentDirectory);
                    ImGuiNET.ImGui.Text(isFolder ? "文件夹名称：" : "文件名称（可含扩展名）：");
                    if (ImGuiNET.ImGui.IsWindowAppearing()) ImGuiNET.ImGui.SetKeyboardFocusHere();
                    ImGuiNET.ImGui.SetNextItemWidth(360f);
                    bool submit = ImGuiNET.ImGui.InputText("##fileop_name", ref _nameBuffer, 260,
                        ImGuiInputTextFlags.EnterReturnsTrue | ImGuiInputTextFlags.AutoSelectAll);
                    if (!isFolder)
                        ImGuiNET.ImGui.TextDisabled("将创建一个空文件（例如 note.txt / sample.cs）。");
                    DrawError();
                    if (ImGuiNET.ImGui.Button(isFolder ? "创建文件夹" : "创建文件", new Vector2(120f, 0f)) || submit)
                        TryCreate();
                    ImGuiNET.ImGui.SameLine();
                    if (ImGuiNET.ImGui.Button("取消", new Vector2(100f, 0f)) || escape) Close();
                    break;
                }
                case Mode.Rename:
                {
                    bool isDir = Directory.Exists(_targetPath);
                    ImGuiNET.ImGui.TextDisabled(isDir ? "重命名文件夹" : "重命名文件");
                    PushWrappedText(_targetPath);
                    ImGuiNET.ImGui.Text("新名称：");
                    if (ImGuiNET.ImGui.IsWindowAppearing()) ImGuiNET.ImGui.SetKeyboardFocusHere();
                    ImGuiNET.ImGui.SetNextItemWidth(360f);
                    bool submit = ImGuiNET.ImGui.InputText("##fileop_name", ref _nameBuffer, 260,
                        ImGuiInputTextFlags.EnterReturnsTrue | ImGuiInputTextFlags.AutoSelectAll);
                    DrawError();
                    if (ImGuiNET.ImGui.Button("重命名", new Vector2(120f, 0f)) || submit)
                        TryRename();
                    ImGuiNET.ImGui.SameLine();
                    if (ImGuiNET.ImGui.Button("取消", new Vector2(100f, 0f)) || escape) Close();
                    break;
                }
                case Mode.Delete:
                {
                    bool isDir = Directory.Exists(_targetPath);
                    ImGuiNET.ImGui.Text(isDir ? "确认删除文件夹？" : "确认删除文件？");
                    ImGuiNET.ImGui.TextDisabled($"类型：{(isDir ? "文件夹" : "文件")} · 名称：{Path.GetFileName(_targetPath)}");
                    PushWrappedText(_targetPath);
                    ImGuiNET.ImGui.TextColored(new Vector4(1f, 0.72f, 0.35f, 1f),
                        "将移入系统回收站，可在回收站中恢复（不是永久删除）。");
                    DrawError();
                    if (_deleteInProgress)
                    {
                        ImGuiNET.ImGui.TextColored(new Vector4(0.6f, 0.85f, 1f, 1f), "正在移到回收站，请稍候…（界面保持响应）");
                        ImGuiNET.ImGui.BeginDisabled();
                        ImGuiNET.ImGui.Button("移到回收站", new Vector2(130f, 0f));
                        ImGuiNET.ImGui.SameLine();
                        ImGuiNET.ImGui.Button("取消", new Vector2(100f, 0f));
                        ImGuiNET.ImGui.EndDisabled();
                        break;
                    }
                    ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.62f, 0.22f, 0.2f, 1f));
                    ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.74f, 0.28f, 0.25f, 1f));
                    ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.55f, 0.18f, 0.16f, 1f));
                    bool confirm = ImGuiNET.ImGui.Button("移到回收站", new Vector2(130f, 0f));
                    ImGuiNET.ImGui.PopStyleColor(3);
                    ImGuiNET.ImGui.SameLine();
                    if (!_deleteInProgress && (ImGuiNET.ImGui.Button("取消", new Vector2(100f, 0f)) || escape)) Close();
                    if (confirm) TryDelete();
                    break;
                }
            }
        }

        private void DrawError()
        {
            if (_error.Length > 0)
                ImGuiNET.ImGui.TextColored(new Vector4(1f, 0.45f, 0.35f, 1f), _error);
        }

        private static void PushWrappedText(string text)
        {
            ImGuiNET.ImGui.PushTextWrapPos(ImGuiNET.ImGui.GetCursorPosX() + 460f);
            ImGuiNET.ImGui.TextWrapped(text);
            ImGuiNET.ImGui.PopTextWrapPos();
        }

        private void TryCreate()
        {
            if (!TryBuildTarget(out string target, out string error))
            {
                _error = error;
                return;
            }

            bool isFolder = _mode == Mode.NewFolder;
            try
            {
                if (isFolder)
                {
                    Directory.CreateDirectory(target);
                }
                else
                {
                    using (File.Create(target)) { }
                }
            }
            catch (Exception ex)
            {
                _error = (isFolder ? "创建文件夹失败：" : "创建文件失败：") + ex.Message;
                DebugLog.Warn($"[文件操作] 创建失败：{target}（{ex.GetType().Name}: {ex.Message}）");
                return;
            }

            var result = new FileOperationResult(
                isFolder ? FileOperationKind.NewFolder : FileOperationKind.NewFile,
                _parentDirectory, target, isFolder);
            CloseAndComplete(result);
        }

        private void TryRename()
        {
            if (!TryBuildTarget(out string target, out string error))
            {
                _error = error;
                return;
            }

            string source;
            try { source = Path.GetFullPath(_targetPath); }
            catch { _error = "源路径无效"; return; }
            if (string.Equals(source, target, StringComparison.OrdinalIgnoreCase))
            {
                Close();
                return;
            }

            bool isFolder = Directory.Exists(source);
            if (!isFolder && !File.Exists(source))
            {
                _error = "源文件/文件夹不存在";
                return;
            }
            try
            {
                if (isFolder) Directory.Move(source, target);
                else File.Move(source, target);
            }
            catch (Exception ex)
            {
                _error = "重命名失败：" + ex.Message;
                DebugLog.Warn($"[文件操作] 重命名失败：{source} → {target}（{ex.GetType().Name}: {ex.Message}）");
                return;
            }

            CloseAndComplete(new FileOperationResult(FileOperationKind.Rename, source, target, isFolder));
        }

        private void TryDelete()
        {
            if (_deleteInProgress) return;
            string target = _targetPath;
            bool isFolder = Directory.Exists(target);
            if (!isFolder && !File.Exists(target))
            {
                _error = "路径不存在";
                return;
            }
            // 2026-12-22：回收站删除是同步 Shell/VB 调用（首次还会 JIT + 加载 Microsoft.VisualBasic.FileIO + Shell 初始化），
            // 在 ImGui 帧内直接调用会卡死编辑器数秒。改为 STA 后台线程执行，结果在下一帧 Draw 回到主线程统一收口
            // （Completed/RefreshCatalog 仍在 UI 线程执行，不引入跨线程访问 UI）。
            _deleteInProgress = true;
            _error = string.Empty;
            bool isDirLocal = isFolder;
            var worker = new Thread(() =>
            {
                bool ok = false; string err = string.Empty;
                try { ok = DeleteToRecycleBin(target, out err); }
                catch (Exception ex) { err = "移到回收站失败：" + ex.Message; }
                _deleteResults.Enqueue((ok, err, target, isDirLocal));
            })
            {
                IsBackground = true,
                Name = "StoneEngine.RecycleBinDelete",
            };
            try { worker.SetApartmentState(ApartmentState.STA); } catch { /* 非 Windows 忽略 */ }
            worker.Start();
        }

        private void DrainDeleteResults()
        {
            while (_deleteResults.TryDequeue(out var r))
            {
                _deleteInProgress = false;
                if (_mode != Mode.Delete) continue;
                if (r.Ok)
                {
                    CloseAndComplete(new FileOperationResult(FileOperationKind.Delete, r.Path, null, r.IsDirectory));
                }
                else
                {
                    _error = r.Error.Length > 0 ? r.Error : "移到回收站失败";
                }
            }
        }

        private bool TryBuildTarget(out string target, out string error)
        {
            target = string.Empty;
            error = string.Empty;
            string name = _nameBuffer.Trim();
            if (name.Length == 0) { error = "名称不能为空"; return false; }
            if (name == "." || name == "..") { error = "名称不能是 . 或 .."; return false; }
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                error = "名称包含非法字符";
                return false;
            }
            if (name.EndsWith(".", StringComparison.Ordinal) || name.EndsWith(" ", StringComparison.Ordinal))
            {
                error = "名称不能以空格或 . 结尾";
                return false;
            }
            if (IsReservedDeviceName(name))
            {
                error = "名称是 Windows 保留设备名";
                return false;
            }

            string parent = _mode == Mode.Rename
                ? (Path.GetDirectoryName(_targetPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) ?? string.Empty)
                : _parentDirectory;
            if (parent.Length == 0 || !Directory.Exists(parent))
            {
                error = "目标文件夹不存在";
                return false;
            }

            try
            {
                target = Path.GetFullPath(Path.Combine(parent, name));
            }
            catch
            {
                target = string.Empty;
                error = "名称或路径无效";
                return false;
            }

            string root;
            try { root = Path.GetFullPath(_rootBoundary).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
            catch { root = _rootBoundary.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
            string prefix = root + Path.DirectorySeparatorChar;
            if (!target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                error = "目标不在项目范围内";
                return false;
            }

            bool exists = File.Exists(target) || Directory.Exists(target);
            if (exists)
            {
                string oldFull;
                try { oldFull = _mode == Mode.Rename ? Path.GetFullPath(_targetPath) : string.Empty; }
                catch { oldFull = string.Empty; }
                if (_mode != Mode.Rename || !string.Equals(oldFull, target, StringComparison.OrdinalIgnoreCase))
                {
                    error = "同名文件或文件夹已存在";
                    return false;
                }
            }
            return true;
        }

        private void CloseAndComplete(FileOperationResult result)
        {
            _mode = Mode.None;
            _openRequested = false;
            _error = string.Empty;
            ImGuiNET.ImGui.CloseCurrentPopup();
            Completed?.Invoke(result);
        }

        private void Close()
        {
            _mode = Mode.None;
            _openRequested = false;
            _error = string.Empty;
            ImGuiNET.ImGui.CloseCurrentPopup();
        }

        private static string UniqueName(string parent, string baseName, string extension, bool isDirectory)
        {
            for (int i = 1; i < 1000; i++)
            {
                string name = i == 1 ? baseName + extension : $"{baseName} ({i}){extension}";
                string full = Path.Combine(parent, name);
                if (!File.Exists(full) && !Directory.Exists(full)) return name;
            }
            return baseName + extension;
        }

        private static bool IsReservedDeviceName(string name)
        {
            string stem = name.Split('.')[0].Trim().ToUpperInvariant();
            if (stem == "CON" || stem == "PRN" || stem == "AUX" || stem == "NUL") return true;
            if (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal))
                && stem[3] >= '1' && stem[3] <= '9')
                return true;
            return false;
        }

        /// <summary>
        /// 文件/文件夹移入系统回收站。失败返回 false 并把错误交给对话框显示；绝不回退为永久删除。
        /// </summary>
        public static bool DeleteToRecycleBin(string path, out string error)
        {
            error = string.Empty;
            try
            {
                if (Directory.Exists(path))
                {
                    FileSystem.DeleteDirectory(path, UIOption.OnlyErrorDialogs,
                        RecycleOption.SendToRecycleBin, UICancelOption.DoNothing);
                }
                else if (File.Exists(path))
                {
                    FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs,
                        RecycleOption.SendToRecycleBin, UICancelOption.DoNothing);
                }
                else
                {
                    error = "路径不存在";
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                error = "移到回收站失败：" + ex.Message;
                DebugLog.Warn($"[文件操作] 移到回收站失败：{path}（{ex.GetType().Name}: {ex.Message}）");
                return false;
            }
        }
    }
}
