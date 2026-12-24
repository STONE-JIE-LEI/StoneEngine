using System;
using System.Collections.Concurrent;
using System.Text;
using StoneEngine.Core;

namespace StoneEngine.Editor;

/// <summary>
/// 2026-12-22 全局异常捕获（Editor 侧）：
/// EngineGame 主循环 / ImGui 面板的未处理异常经 GlobalExceptionGuard 送到这里后，
/// 弹出错误/警告弹窗、打印控制台，并在视口预览（F6）期间安全结束本次预览回到编辑态，
/// 而不是让异常打穿 MonoGame 主循环终止整个编辑器进程。
/// </summary>
public sealed partial class EditorApp
{
	private int _exceptionMainThreadId;
	private readonly ConcurrentQueue<GameExceptionInfo> _pendingExceptionReports = new();
	private bool _exceptionDialogOpen;
	private bool _exceptionDialogFocusPending;
	private bool _exceptionDialogWasPlay;
	private bool _exceptionDialogStoppedPlay;
	private string _exceptionDialogTitle = string.Empty;
	private string _exceptionDialogHint = string.Empty;
	private string _exceptionDialogSummary = string.Empty;
	private string _exceptionDialogDetails = string.Empty;
	private string _lastExceptionSignature = string.Empty;
	private string _lastExceptionSource = string.Empty;
	private int _exceptionDialogRepeatCount;
	private int _exceptionDialogTotalCount;
	private bool _exceptionGuardTestFired;
	private bool _exceptionGuardTestChecked;

	/// <summary>是否有未关闭的全局异常弹窗（诊断/取证/自检用）。</summary>
	public bool HasGlobalExceptionDialog => _exceptionDialogOpen;
	/// <summary>最近一次弹窗对应的异常来源阶段（诊断/取证用）。</summary>
	public string LastExceptionSource => _lastExceptionSource;
	/// <summary>Editor 侧处理（弹窗/恢复）过的异常总次数。</summary>
	public int HandledExceptionCount => _exceptionDialogTotalCount;

	/// <summary>是否为任一自检模式：自检依赖异常冒泡判失败，保持旧行为，不吞异常。</summary>
	private bool IsAnySelfCheckMode =>
		_options.SelfCheck || _options.TabsSelfCheck || _options.TplSelfCheck || _options.NodeRefSelfCheck
		|| _options.DisabledSelfCheck || _options.StampSelfCheck || _options.LevelSlotSelfCheck;

	/// <summary>构造期安装：全局异常订阅、WinForms 线程异常兜底、自检模式保持异常冒泡。</summary>
	private void InstallGlobalExceptionGuard()
	{
		_exceptionMainThreadId = Environment.CurrentManagedThreadId;
		GlobalExceptionGuard.InstallGlobalHandlers();
		if (IsAnySelfCheckMode)
		{
			// 自检/回归依赖异常冒泡到进程退出码；不改变其行为（仍由 ImGuiSystem 内部捕获 UI 异常）。
			CatchLoopExceptions = false;
			return;
		}
		GlobalExceptionGuard.ExceptionCaptured += OnGlobalExceptionCaptured;
		// WinForms 对话框/消息泵线程的未处理异常：订阅 ThreadException（若宿主已建控件，SetUnhandledExceptionMode 不可改，跳过即可；不影响主循环捕获）。
		try { System.Windows.Forms.Application.ThreadException += OnWinFormsThreadException; } catch { }
		try { System.Windows.Forms.Application.SetUnhandledExceptionMode(System.Windows.Forms.UnhandledExceptionMode.CatchException); }
		catch (Exception ex) { DebugLog.Warn("[全局异常] WinForms ThreadException 模式保留宿主默认（主循环捕获仍生效）：" + ex.Message); }
	}

	private void OnWinFormsThreadException(object sender, System.Threading.ThreadExceptionEventArgs e)
	{
		if (e.Exception != null) GlobalExceptionGuard.Capture(e.Exception, "WinForms.ThreadException", "UI 消息泵线程");
	}

	/// <summary>全局异常回调入口：非主线程的异常排队，交给 UI 帧统一处理（避免跨线程 StopPlay/ImGui 状态竞争）。</summary>
	private void OnGlobalExceptionCaptured(GameExceptionInfo info)
	{
		if (info == null) return;
		if (Environment.CurrentManagedThreadId != _exceptionMainThreadId)
		{
			_pendingExceptionReports.Enqueue(info);
			return;
		}
		HandleCapturedException(info);
	}

	private void DrainPendingExceptionReports()
	{
		while (_pendingExceptionReports.TryDequeue(out GameExceptionInfo? info))
		{
			if (info != null) HandleCapturedException(info);
		}
	}

	/// <summary>主线程：记录并弹出错误/警告弹窗；若正在视口预览则安全 StopPlay 回编辑态。</summary>
	private void HandleCapturedException(GameExceptionInfo info)
	{
		try
		{
			bool isUi = string.Equals(info.Source, "ImGui.OnFrame", StringComparison.Ordinal);
			bool wasPlaying = IsPlaying && !isUi;
			string signature = info.Exception.GetType().FullName + "|" + info.Exception.Message + "|" + info.Source;
			bool sameOpen = _exceptionDialogOpen && string.Equals(signature, _lastExceptionSignature, StringComparison.Ordinal);
			if (sameOpen)
			{
				_exceptionDialogRepeatCount++;
			}
			else
			{
				_exceptionDialogOpen = true;
				_exceptionDialogFocusPending = true;
				_lastExceptionSignature = signature;
				_exceptionDialogRepeatCount = 1;
				_exceptionDialogWasPlay = wasPlaying;
				_exceptionDialogTitle = wasPlaying ? "视口运行时异常已捕获" : (isUi ? "界面绘制异常已捕获" : "编辑器异常已捕获");
				_exceptionDialogHint = wasPlaying
					? "未处理异常已在主循环边界被拦截。本次视口预览已安全结束，编辑器不会被终止；请查看控制台/以下堆栈修复后重新运行。"
					: (isUi ? "某个 ImGui 面板绘制时抛出异常：该面板本帧剩余内容可能缺失，其它面板与编辑器仍继续运行。"
						: "主循环异常已在全局边界被拦截，编辑器继续运行（当前帧可能不完整）。请查看控制台/以下堆栈。" );
				_exceptionDialogSummary = info.Summary;
				_exceptionDialogDetails = BuildExceptionDetails(info);
				_lastExceptionSource = info.Source;
			}
			_exceptionDialogTotalCount++;
			Console.WriteLine("[全局异常] 已拦截并弹窗：source=" + info.Source + " type=" + info.Exception.GetType().Name + " wasPlaying=" + wasPlaying + " dialogOpen=" + _exceptionDialogOpen);
			if (wasPlaying)
			{
				try { StopPlay(); }
				catch (Exception stopError) { DebugLog.Error("[全局异常] 异常后停止视口预览失败（继续尝试恢复编辑态）", stopError); }
				_exceptionDialogStoppedPlay = !IsPlaying;
				Console.WriteLine("[全局异常] 视口预览已安全结束：" + _exceptionDialogStoppedPlay + "（编辑器继续运行）");
			}
		}
		catch (Exception handlerError)
		{
			// 处理异常时再次出错：只记控制台，绝不再外抛（否则会递归/终止）。
			try { Console.Error.WriteLine("[全局异常] 弹窗/恢复处理自身失败（已忽略）：" + handlerError); } catch { }
		}
	}

	private static string BuildExceptionDetails(GameExceptionInfo info)
	{
		var sb = new StringBuilder();
		sb.AppendLine("时间: " + info.Time.ToString("yyyy-MM-dd HH:mm:ss.fff"));
		sb.AppendLine("来源: " + info.Source + (info.Context.Length > 0 ? "  (" + info.Context + ")" : string.Empty));
		sb.AppendLine("异常: " + info.Exception.GetType().FullName);
		sb.AppendLine("消息: " + info.Exception.Message);
		sb.AppendLine("线程: " + info.ThreadId + "  序号: #" + info.Sequence);
		sb.AppendLine();
		sb.AppendLine("--- 堆栈（亦已输出到控制台 / 调试日志）---");
		sb.AppendLine(info.Exception.ToString());
		if (GlobalExceptionGuard.LastLogPath != null)
			sb.AppendLine("落盘日志: " + GlobalExceptionGuard.LastLogPath);
		return sb.ToString();
	}

	/// <summary>异常弹窗（注册为 ImGui.OnFrame 最后一个订阅者，绘制在 UI 最上层；普通窗口而非 BeginPopupModal）。</summary>
	private void DrawExceptionDialog()
	{
		DrainPendingExceptionReports();
		if (!_exceptionDialogOpen) return;
		var vp = ImGuiNET.ImGui.GetMainViewport();
		ImGuiNET.ImGui.SetNextWindowSize(new System.Numerics.Vector2(840f, 600f), ImGuiNET.ImGuiCond.Appearing);
		ImGuiNET.ImGui.SetNextWindowPos(vp.Pos + vp.Size * 0.5f, ImGuiNET.ImGuiCond.Always, new System.Numerics.Vector2(0.5f, 0.5f));
		if (_exceptionDialogFocusPending)
		{
			ImGuiNET.ImGui.SetNextWindowFocus();
			_exceptionDialogFocusPending = false;
		}
		bool open = true;
		const ImGuiNET.ImGuiWindowFlags flags = ImGuiNET.ImGuiWindowFlags.NoDocking | ImGuiNET.ImGuiWindowFlags.NoCollapse;
		bool drawn = ImGuiNET.ImGui.Begin("异常捕获 — 编辑器继续运行", ref open, flags);
		try
		{
			if (drawn)
			{
				var accent = _exceptionDialogWasPlay
					? new System.Numerics.Vector4(1f, 0.42f, 0.36f, 1f)
					: new System.Numerics.Vector4(1f, 0.78f, 0.32f, 1f);
				ImGuiNET.ImGui.PushStyleColor(ImGuiNET.ImGuiCol.Text, accent);
				ImGuiNET.ImGui.TextWrapped("[!] " + _exceptionDialogTitle);
				ImGuiNET.ImGui.PopStyleColor();
				ImGuiNET.ImGui.Separator();
				ImGuiNET.ImGui.TextWrapped(_exceptionDialogHint);
				if (_exceptionDialogRepeatCount > 1)
				{
					ImGuiNET.ImGui.PushStyleColor(ImGuiNET.ImGuiCol.Text, accent);
					ImGuiNET.ImGui.TextWrapped("同一异常已再次发生 " + _exceptionDialogRepeatCount + " 次（已合并提示，不刷屏）。");
					ImGuiNET.ImGui.PopStyleColor();
				}
				ImGuiNET.ImGui.Spacing();
				ImGuiNET.ImGui.TextDisabled("异常摘要");
				ImGuiNET.ImGui.PushStyleColor(ImGuiNET.ImGuiCol.Text, accent);
				ImGuiNET.ImGui.TextWrapped(_exceptionDialogSummary);
				ImGuiNET.ImGui.PopStyleColor();
				ImGuiNET.ImGui.Spacing();
				ImGuiNET.ImGui.TextDisabled("完整错误信息（已同时打印到控制台/调试日志）");
				ImGuiNET.ImGui.BeginChild("##stone_exception_details", new System.Numerics.Vector2(0f, 360f), ImGuiNET.ImGuiChildFlags.Borders, ImGuiNET.ImGuiWindowFlags.HorizontalScrollbar);
				ImGuiNET.ImGui.PushTextWrapPos(0f);
				ImGuiNET.ImGui.TextUnformatted(_exceptionDialogDetails);
				ImGuiNET.ImGui.PopTextWrapPos();
				ImGuiNET.ImGui.EndChild();
				ImGuiNET.ImGui.Spacing();
				if (ImGuiNET.ImGui.Button("复制错误信息", new System.Numerics.Vector2(130f, 0f)))
				{
					try { ImGuiNET.ImGui.SetClipboardText(_exceptionDialogDetails); ShowToast("已复制异常信息到剪贴板", 2.5f); } catch { }
				}
				ImGuiNET.ImGui.SameLine();
				if (ImGuiNET.ImGui.Button("显示控制台", new System.Numerics.Vector2(110f, 0f)))
				{
					Flags.ShowConsole = true;
				}
				ImGuiNET.ImGui.SameLine();
				if (ImGuiNET.ImGui.Button("关闭", new System.Numerics.Vector2(100f, 0f)))
				{
					_exceptionDialogOpen = false;
				}
			}
		}
		finally
		{
			try { ImGuiNET.ImGui.End(); } catch { }
			if (!open) _exceptionDialogOpen = false;
		}
	}

	/// <summary>
	/// 仅用于 <c>--exception-guard-test</c> 的端到端验证：在 F6 视口预览运行中注入一次异常，
	/// 由全局异常守卫拦截后弹窗、结束预览、编辑器继续跑完整段 smoke 并正常退出。
	/// 普通运行绝不启用。
	/// </summary>
	private void InstallExceptionGuardSmoke()
	{
		if (!_options.ExceptionGuardTest) return;
		Ticking += (_, _) =>
		{
			if (!_exceptionGuardTestFired && IsPlaying && _frameCount >= 24)
			{
				_exceptionGuardTestFired = true;
				Console.WriteLine("[异常守卫测试] 在视口预览帧 " + _frameCount + " 注入未处理异常…");
				throw new InvalidOperationException("[ExceptionGuardTest] 注入的视口运行时异常（端到端测试）");
			}
			if (_exceptionGuardTestFired && !_exceptionGuardTestChecked && _frameCount >= 30)
			{
				_exceptionGuardTestChecked = true;
				bool pass = _exceptionDialogOpen && !IsPlaying && GlobalExceptionGuard.CapturedCount > 0;
				Console.WriteLine("[异常守卫测试] " + (pass ? "PASS" : "FAIL") +
					" dialogOpen=" + _exceptionDialogOpen + " isPlaying=" + IsPlaying + " captured=" + GlobalExceptionGuard.CapturedCount + " source=" + _lastExceptionSource);
				if (!pass) Environment.ExitCode = 1;
			}
		};
	}
}
