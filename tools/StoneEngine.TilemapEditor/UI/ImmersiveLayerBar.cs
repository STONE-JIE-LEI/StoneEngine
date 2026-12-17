using System.Drawing;
using System.Windows.Forms;
using StoneEngine.TilemapEditor.Models;

namespace StoneEngine.TilemapEditor.UI;

/// <summary>
///  沉浸式模式下的右侧极简面板：仅提供「可见/隐藏」与「锁定/解锁」两个按钮作用于当前活跃图层，
///  外加一个只读标签显示当前图层名（便于区分按钮作用对象）。切换图层需退出沉浸式模式。
/// </summary>
internal sealed class ImmersiveLayerBar : UserControl
{
    private readonly Label _lblName;
    private readonly Button _btnVisible;
    private readonly Button _btnLock;
    private EditorLayer? _active;

    /// <summary>可见/锁定状态变更后触发（用于刷新画布并标记脏数据）。</summary>
    public event Action? LayerAction;

    public ImmersiveLayerBar()
    {
        Dock = DockStyle.Fill;
        BackColor = Color.FromArgb(45, 45, 48);

        _lblName = new Label
        {
            Dock = DockStyle.Top,
            Height = 30,
            ForeColor = Color.LightGray,
            BackColor = Color.FromArgb(37, 37, 38),
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Microsoft YaHei UI", 9F),
            Text = "(无活跃图层)",
        };

        _btnVisible = new Button
        {
            Dock = DockStyle.Top,
            Height = 44,
            Text = "可见 / 隐藏",
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(0, 122, 204),
            ForeColor = Color.White,
            Font = new Font("Microsoft YaHei UI", 9F),
            Margin = new Padding(0),
        };
        _btnVisible.FlatAppearance.BorderSize = 0;

        _btnLock = new Button
        {
            Dock = DockStyle.Top,
            Height = 44,
            Text = "锁定 / 解锁",
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(0, 122, 204),
            ForeColor = Color.White,
            Font = new Font("Microsoft YaHei UI", 9F),
            Margin = new Padding(0),
        };
        _btnLock.FlatAppearance.BorderSize = 0;

        _btnVisible.Click += (_, _) =>
        {
            if (_active == null) return;
            _active.Visible = !_active.Visible;
            Refresh();
            LayerAction?.Invoke();
        };
        _btnLock.Click += (_, _) =>
        {
            if (_active == null) return;
            _active.Locked = !_active.Locked;
            Refresh();
            LayerAction?.Invoke();
        };

        Controls.Add(_btnLock);
        Controls.Add(_btnVisible);
        Controls.Add(_lblName);
    }

    /// <summary>设置当前作用图层（null = 无活跃图层，按钮禁用）。</summary>
    public void SetActive(EditorLayer? layer)
    {
        _active = layer;
        Refresh();
    }

    public override void Refresh()
    {
        if (_active == null)
        {
            _lblName.Text = "(无活跃图层)";
            _btnVisible.Enabled = false;
            _btnLock.Enabled = false;
            return;
        }
        _btnVisible.Enabled = true;
        _btnLock.Enabled = true;
        _lblName.Text = "当前图层: " + _active.Name;
        _btnVisible.Text = _active.Visible ? "隐藏图层" : "显示图层";
        _btnLock.Text = _active.Locked ? "解锁图层" : "锁定图层";
    }
}
