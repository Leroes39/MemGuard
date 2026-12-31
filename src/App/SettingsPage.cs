using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using MemGuard.Core;

namespace MemGuard.UI
{
    /// <summary>Settings page: one custom-painted scroll canvas + real input controls + fixed save bar.</summary>
    internal sealed class SettingsPage : PageBase, IWheelScrollable
    {
        private enum FeedbackKind { Default, Dirty, Saved, Defaults, Error }

        // Page chrome
        private readonly BufferedPanel _scroll;
        private readonly PillButton _save;
        private readonly PillButton _reset;
        private float _x0, _cw, _bannerTop, _viewY, _footerY, _footerTextW;
        private float _vmCardTop;
        private bool _banner;
        private bool _layoutOk;

        // Scroll state
        private readonly List<Action<Graphics>> _ops = new List<Action<Graphics>>();
        private readonly List<Control> _controls = new List<Control>();
        private readonly Dictionary<Control, RectangleF> _rects = new Dictionary<Control, RectangleF>();
        private float _contentH, _contentW;
        private float _scrollOffset;
        private float _scrollAnimFrom;
        private float _scrollAnimTo = float.NaN;
        private float _scrollAnimT = 1f;
        private bool _dragThumb;
        private float _dragGrab;
        private float _sbThumbY, _sbThumbH, _sbTrackTop, _sbTrackH;
        private Bitmap _cacheBmp;
        private bool _cacheDirty = true;
        private bool _cacheDeferred;
        private string _cacheThemeId = "";
        private System.Windows.Forms.Timer _applyTimer;
        private long _scrollActiveUntilTicks;

        // Data / state
        private bool _loadedOnce;
        private bool _loading;
        private bool _loadingStartup;
        private string _regularHint = "修改后请点击“保存设置”，保存后立即生效";
        private string _feedbackText = "修改后请点击“保存设置”，保存后立即生效";
        private FeedbackKind _feedbackKind = FeedbackKind.Default;
        private System.Windows.Forms.Timer _feedbackTimer;
        private string _startupMessage = "";
        private bool _startupOk;
        private string _updateStatus = "";
        private bool _updateBusy;
        private bool _updateError;
        private bool _updateHasNew;

        // Controls
        private readonly Stepper _officeInterval;
        private readonly Stepper _gameInterval;
        private readonly Stepper _cooldown;
        private readonly Stepper _officeThreshold;
        private readonly Stepper _gameThreshold;
        private readonly Stepper _criticalThreshold;
        private readonly Stepper _minAvail;
        private readonly Stepper _criticalMinAvail;
        private readonly OptionCard _modeSmart;
        private readonly OptionCard _modeInterval;
        private readonly ToggleSwitch _preGameClean;
        private readonly ToggleSwitch _autoDetectGames;
        private readonly ToggleSwitch _allowTrimGames;
        private readonly ToggleSwitch _startMinimized;
        private readonly ToggleSwitch _trimSystemCache;
        private readonly ToggleSwitch _autoStart;
        private readonly ToggleSwitch _autoUpdate;
        private readonly DarkTextBox _gameProcesses;
        private readonly DarkTextBox _extraExcluded;
        private readonly DarkTextBox _focusApps;
        private readonly PillButton _btnOpenDir;
        private readonly PillButton _btnProject;
        private readonly PillButton _btnCheckUpdate;
        private readonly ThemeSwatch[] _themeSwatches = new ThemeSwatch[7];

        // Virtual memory card state (independent from the Save button; applied immediately after confirmation)
        private const int VmCustomTag = -1;
        private const int VmNoneTag = -2;
        private static readonly int[] VmSizes = new int[] { 0, 4096, 8192, 12288, 16384, 24576, 32768, VmCustomTag };
        private static readonly string[] VmLabels = new string[] { "系统管理（推荐）", "4 GB", "8 GB", "12 GB", "16 GB", "24 GB", "32 GB", "自定义" };
        private readonly Panel _vmPresetPanel;
        private readonly ChipOption[] _vmChips = new ChipOption[8];
        private readonly Panel _vmDrivePanel;
        private readonly List<ChipOption> _vmDriveChips = new List<ChipOption>();
        private readonly Stepper _vmInitGB;
        private readonly Stepper _vmMaxGB;
        private readonly PillButton _vmApplyBtn;
        private int _vmSelected = VmNoneTag;
        private string _vmSelectedDrive = "";
        private bool _vmUserPicked;
        private bool _vmKeepSelection;
        private bool _vmApplying;
        private bool _vmLoadingChips;
        private string _vmResultText = "";
        private bool _vmResultOk;

        public SettingsPage(MainForm host) : base(host)
        {
            _scroll = new BufferedPanel();
            _scroll.Surface = SurfaceKind.Bg;
            _scroll.Paint += OnScrollPaint;
            _scroll.MouseDown += OnScrollMouseDown;
            _scroll.MouseMove += OnScrollMouseMove;
            _scroll.MouseUp += OnScrollMouseUp;
            _applyTimer = new System.Windows.Forms.Timer();
            _applyTimer.Interval = 15;
            _applyTimer.Tick += OnApplyTimerTick;

            _officeInterval = MakeStepper("办公模式整理间隔", "分钟", 1, 180, 1);
            _gameInterval = MakeStepper("游戏模式整理间隔", "分钟", 1, 180, 1);
            _cooldown = MakeStepper("阈值触发最短间隔", "秒", 30, 900, 30);
            _officeThreshold = MakeStepper("办公模式占用阈值", "%", 50, 95, 1);
            _gameThreshold = MakeStepper("游戏模式占用阈值", "%", 50, 95, 1);
            _criticalThreshold = MakeStepper("临界占用阈值", "%", 60, 99, 1);
            _minAvail = MakeStepper("最低可用内存", "MB", 300, 8192, 100);
            _criticalMinAvail = MakeStepper("临界最低可用内存", "MB", 200, 4096, 100);

            _modeSmart = new OptionCard();
            _modeSmart.BackColor = Theme.Card;
            _modeSmart.Title = "智能守护（推荐）";
            _modeSmart.Desc = "自动整理统一用深度整理（同一键轻松）：达到占用阈值或可用内存下限时触发，并做周期复查";
            _modeSmart.CheckedChanged += OnFieldChanged;
            _modeInterval = new OptionCard();
            _modeInterval.BackColor = Theme.Card;
            _modeInterval.Title = "固定周期";
            _modeInterval.Desc = "每 N 分钟自动执行一次深度整理（同一键轻松，不要求达到阈值）";
            _modeInterval.CheckedChanged += OnFieldChanged;

            _preGameClean = MakeToggle("游戏启动时预清理", "检测到游戏进程启动时，先执行一次深度整理（同一键轻松；需开启自动守护）");
            _autoDetectGames = MakeToggle("自动识别游戏", "监测到名单中的游戏进程时自动进入游戏模式并保护它");
            _allowTrimGames = MakeToggle("深度整理时也整理游戏进程", "可能造成游戏短暂卡顿；默认关闭。开启后深度整理也会整理游戏进程的工作集");
            _allowTrimGames.WarningStyle = true;
            _startMinimized = MakeToggle("启动后直接最小化到托盘", "下次启动生效；后台守护照常运行");
            _trimSystemCache = MakeToggle("深度整理时裁剪系统文件缓存", "需要管理员权限；可能让系统短时间重新读盘，通常影响很小");
            _autoStart = MakeToggle("开机自动启动", "管理员模式使用计划任务；受限模式使用当前用户启动项；移动文件夹后需重新勾选");
            _autoStart.CheckedChanged += OnAutoStartToggled;
            _autoUpdate = MakeToggle("自动检测更新", "启动软件时自动检测更新；关闭后仍可手动检测");
            _autoUpdate.AccessibleDescription = "开启「自动检测更新」后，启动软件时自动检测更新（每次启动一次）；关闭后仍可手动检测";
            _autoUpdate.CheckedChanged += OnAutoUpdateToggled;
            _preGameClean.CheckedChanged += OnFieldChanged;
            _autoDetectGames.CheckedChanged += OnFieldChanged;
            _allowTrimGames.CheckedChanged += OnFieldChanged;
            _startMinimized.CheckedChanged += OnFieldChanged;
            _trimSystemCache.CheckedChanged += OnFieldChanged;

            _gameProcesses = new DarkTextBox();
            _gameProcesses.BackColor = Theme.Card;
            _gameProcesses.Placeholder = "每行一个或用逗号分隔，例如：nightreign, r5apex, r5apex_dx12, eldenring";
            _gameProcesses.SetAccessibleLabel("游戏进程名单");
            _gameProcesses.ValueChanged += OnFieldChanged;
            _extraExcluded = new DarkTextBox();
            _extraExcluded.BackColor = Theme.Card;
            _extraExcluded.Placeholder = "例如：explorer, 你不想被整理的应用进程名";
            _extraExcluded.SetAccessibleLabel("永不整理的进程名单");
            _extraExcluded.ValueChanged += OnFieldChanged;
            _focusApps = new DarkTextBox();
            _focusApps.BackColor = Theme.Card;
            _focusApps.Placeholder = "例如：wps, wpp, et, acad, acadlt, wpspdf（逗号或换行分隔）";
            _focusApps.SetAccessibleLabel("重点应用名单");
            _focusApps.ValueChanged += OnFieldChanged;

            _btnOpenDir = new PillButton();
            _btnOpenDir.Kind = ButtonKind.Secondary;
            _btnOpenDir.Icon = IconKind.Folder;
            _btnOpenDir.Text = "打开数据目录";
            _btnOpenDir.FontSize = 12f;
            _btnOpenDir.Surface = SurfaceKind.Card;
            _btnOpenDir.AccessibleName = "打开数据目录";
            _btnOpenDir.Click += OnOpenDataDir;

            _btnProject = new PillButton();
            _btnProject.Kind = ButtonKind.Secondary;
            _btnProject.Icon = IconKind.Info;
            _btnProject.Text = "项目地址";
            _btnProject.FontSize = 12f;
            _btnProject.Surface = SurfaceKind.Card;
            _btnProject.AccessibleName = "项目地址（GitHub）";
            _btnProject.AccessibleDescription = "在默认浏览器打开内存小憩的 GitHub 项目主页";
            _btnProject.Click += OnOpenProject;

            _btnCheckUpdate = new PillButton();
            _btnCheckUpdate.Kind = ButtonKind.Secondary;
            _btnCheckUpdate.Icon = IconKind.Refresh;
            _btnCheckUpdate.Text = "检测更新";
            _btnCheckUpdate.FontSize = 12f;
            _btnCheckUpdate.Surface = SurfaceKind.Card;
            _btnCheckUpdate.AccessibleName = "检测更新";
            _btnCheckUpdate.AccessibleDescription = "手动访问 GitHub Releases 检查是否有新版本；启动时也会自动检测一次（可在下方「自动检测更新」开关关闭）";
            _btnCheckUpdate.Click += OnCheckUpdateClick;

            // Add to scroll canvas in a friendly Tab order.
            AddScrollControl(_officeInterval);
            AddScrollControl(_gameInterval);
            AddScrollControl(_cooldown);
            AddScrollControl(_modeSmart);
            AddScrollControl(_modeInterval);
            AddScrollControl(_preGameClean);
            AddScrollControl(_officeThreshold);
            AddScrollControl(_gameThreshold);
            AddScrollControl(_criticalThreshold);
            AddScrollControl(_minAvail);
            AddScrollControl(_criticalMinAvail);
            AddScrollControl(_autoDetectGames);
            AddScrollControl(_allowTrimGames);
            AddScrollControl(_gameProcesses);
            AddScrollControl(_extraExcluded);
            AddScrollControl(_focusApps);
            AddScrollControl(_startMinimized);
            AddScrollControl(_trimSystemCache);
            AddScrollControl(_autoStart);
            AddScrollControl(_autoUpdate);
            AddScrollControl(_btnOpenDir);
            AddScrollControl(_btnCheckUpdate);
            AddScrollControl(_btnProject);
            AttachScrollBackdrop(_btnOpenDir);
            AttachScrollBackdrop(_btnCheckUpdate);
            AttachScrollBackdrop(_btnProject);

            // Appearance swatches (live, instant save)
            IList<ThemePalette> palettes = Theme.AllPalettes;
            for (int i = 0; i < _themeSwatches.Length && i < palettes.Count; i++)
            {
                ThemeSwatch sw = new ThemeSwatch(palettes[i].Id);
                sw.Surface = SurfaceKind.Card;
                sw.Click += OnThemeSwatchClick;
                _themeSwatches[i] = sw;
                AddScrollControl(sw);
            }

            // Virtual-memory presets live in their own panel so RadioButton grouping never mixes with the trigger-mode cards.
            _vmPresetPanel = new Panel();
            _vmPresetPanel.BackColor = Theme.Card;
            _vmPresetPanel.TabStop = false;
            AddScrollControl(_vmPresetPanel);
            for (int i = 0; i < _vmChips.Length; i++)
            {
                ChipOption chip = new ChipOption();
                chip.Text = VmLabels[i];
                chip.Tag = VmSizes[i];
                chip.AccessibleName = "虚拟内存预设：" + VmLabels[i];
                chip.CheckedChanged += OnVmChipChanged;
                _vmChips[i] = chip;
                _vmPresetPanel.Controls.Add(chip);
            }
            _vmApplyBtn = new PillButton();
            _vmApplyBtn.Kind = ButtonKind.Primary;
            _vmApplyBtn.Icon = IconKind.Save;
            _vmApplyBtn.Text = "应用虚拟内存设置";
            _vmApplyBtn.FontSize = 12f;
            _vmApplyBtn.Radius = 10f;
            _vmApplyBtn.Surface = SurfaceKind.Card;
            _vmApplyBtn.AccessibleName = "应用虚拟内存设置";
            _vmApplyBtn.AccessibleDescription = "确认后修改 Windows 虚拟内存（页面文件）配置，需要管理员权限，通常需要重启后生效";
            AttachScrollBackdrop(_vmApplyBtn);
            _vmApplyBtn.Click += OnVmApplyClick;
            AddScrollControl(_vmApplyBtn);
            _vmDrivePanel = new Panel();
            _vmDrivePanel.BackColor = Theme.Card;
            _vmDrivePanel.TabStop = false;
            AddScrollControl(_vmDrivePanel);
            _vmInitGB = new Stepper();
            _vmInitGB.FieldName = "虚拟内存初始大小";
            _vmInitGB.Unit = "GB";
            _vmInitGB.MinValue = 1;
            _vmInitGB.MaxValue = 64;
            _vmInitGB.StepSize = 1;
            _vmInitGB.SetValueSilent(8);
            _vmInitGB.ValueChanged += OnVmStepperChanged;
            AddScrollControl(_vmInitGB);
            _vmMaxGB = new Stepper();
            _vmMaxGB.FieldName = "虚拟内存最大大小";
            _vmMaxGB.Unit = "GB";
            _vmMaxGB.MinValue = 1;
            _vmMaxGB.MaxValue = 64;
            _vmMaxGB.StepSize = 1;
            _vmMaxGB.SetValueSilent(16);
            _vmMaxGB.ValueChanged += OnVmStepperChanged;
            AddScrollControl(_vmMaxGB);
            Controls.Add(_scroll);

            _save = new PillButton();
            _save.Kind = ButtonKind.Primary;
            _save.Icon = IconKind.Save;
            _save.Text = "保存设置";
            _save.FontSize = 12.5f;
            _save.Surface = SurfaceKind.Surface;
            _save.AccessibleName = "保存设置";
            _save.Click += OnSaveClick;
            Controls.Add(_save);

            _reset = new PillButton();
            _reset.Kind = ButtonKind.Secondary;
            _reset.Icon = IconKind.Undo;
            _reset.Text = "恢复默认值";
            _reset.FontSize = 12.5f;
            _reset.Surface = SurfaceKind.Surface;
            _reset.AccessibleName = "恢复默认值";
            _reset.Click += OnResetClick;
            Controls.Add(_reset);
        }

        private Stepper MakeStepper(string field, string unit, int min, int max, int step)
        {
            Stepper s = new Stepper();
            s.FieldName = field;
            s.Unit = unit;
            s.MinValue = min;
            s.MaxValue = max;
            s.StepSize = step;
            s.SetValueSilent(min);
            s.ValueChanged += OnFieldChanged;
            return s;
        }

        private ToggleSwitch MakeToggle(string name, string desc)
        {
            ToggleSwitch t = new ToggleSwitch();
            t.Text = name;
            t.AccessibleName = name;
            t.AccessibleDescription = desc;
            return t;
        }

        private void AddScrollControl(Control c)
        {
            _controls.Add(c);
            _scroll.Controls.Add(c);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_feedbackTimer != null) { try { _feedbackTimer.Stop(); _feedbackTimer.Dispose(); } catch (Exception) { } _feedbackTimer = null; }
                if (_applyTimer != null) { try { _applyTimer.Stop(); _applyTimer.Dispose(); } catch (Exception) { } _applyTimer = null; }
                if (_cacheBmp != null) { try { _cacheBmp.Dispose(); } catch (Exception) { } _cacheBmp = null; }
            }
            base.Dispose(disposing);
        }

        private void OnThemeSwatchClick(object sender, EventArgs e)
        {
            ThemeSwatch sw = sender as ThemeSwatch;
            if (sw != null) Host.ApplyThemeFromUi(sw.ThemeId);
        }

        private void SyncThemeSwatches()
        {
            for (int i = 0; i < _themeSwatches.Length; i++)
            {
                if (_themeSwatches[i] != null) _themeSwatches[i].Selected = _themeSwatches[i].ThemeId == Theme.ThemeId;
            }
        }

        public override void ApplyTheme()
        {
            _cacheDirty = true;
            base.ApplyTheme();
            SyncThemeSwatches();
            if (_vmPresetPanel != null) _vmPresetPanel.BackColor = Theme.Card;
            if (_vmDrivePanel != null) _vmDrivePanel.BackColor = Theme.Card;
        }

        /// <summary>Pause the drifting backdrop while the user is actively scrolling the settings list (keeps drag/wheel frames cheap).</summary>
        public override bool SuppressAmbient { get { return DateTime.UtcNow.Ticks < _scrollActiveUntilTicks; } }

        protected override bool HideChildrenOnEnter { get { return false; } }

        // ---- Virtual memory card (immediate action, independent from 保存设置) ----
        private static string VmGb(int mb, bool oneDecimal)
        {
            if (mb <= 0) return "0 GB";
            return (mb / 1024.0).ToString(oneDecimal ? "0.0" : "0.#", CultureInfo.InvariantCulture) + " GB";
        }

        public void OnVmInfoUpdated()
        {
            if (!Active || IsDisposed) return;
            if (!_vmApplying && !_vmUserPicked && !_vmKeepSelection) RefreshVmStateFromInfo();
            else SyncDriveChips(Host.VmInfo);
            UpdateVmControls();
            BuildContent();
            ApplyScroll();
            Invalidate();
        }

        private static bool IsVmPreset(int sizeMB)
        {
            for (int i = 1; i < VmSizes.Length - 1; i++) { if (VmSizes[i] == sizeMB) return true; }
            return false;
        }

        private static bool SameRoot(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            return string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        private static int ClampVmGB(int gb)
        {
            if (gb < 1) return 1;
            if (gb > 64) return 64;
            return gb;
        }

        private void RefreshVmStateFromInfo()
        {
            VirtualMemoryInfo info = Host.VmInfo;
            int sel = VmNoneTag;
            int initGb = 8, maxGb = 16;
            string drive = "";
            if (info != null && info.QueryOk)
            {
                if (info.AutomaticManaged) sel = 0;
                else if (info.InitialMB > 0 && info.InitialMB == info.MaximumMB && IsVmPreset(info.InitialMB)) sel = info.InitialMB;
                else sel = VmCustomTag;
                if (!info.AutomaticManaged)
                {
                    if (info.InitialMB > 0) initGb = ClampVmGB((int)Math.Round(info.InitialMB / 1024.0));
                    if (info.MaximumMB > 0) maxGb = ClampVmGB((int)Math.Round(info.MaximumMB / 1024.0));
                    if (initGb > maxGb) initGb = maxGb;
                }
                // Default drive: the drive currently holding the page file, else the system drive, else the first fixed drive.
                if (info.Drives != null)
                {
                    for (int i = 0; i < info.Drives.Length; i++)
                    {
                        VirtualMemoryDrive d = info.Drives[i];
                        if (d != null && d.HasPageFile && !string.IsNullOrEmpty(d.Root)) { drive = d.Root; break; }
                    }
                    if (string.IsNullOrEmpty(drive))
                    {
                        for (int i = 0; i < info.Drives.Length; i++)
                        {
                            VirtualMemoryDrive d = info.Drives[i];
                            if (d != null && d.IsSystemDrive && !string.IsNullOrEmpty(d.Root)) { drive = d.Root; break; }
                        }
                    }
                    if (string.IsNullOrEmpty(drive) && info.Drives.Length > 0 && info.Drives[0] != null) drive = info.Drives[0].Root ?? "";
                }
                if (string.IsNullOrEmpty(drive) && !string.IsNullOrEmpty(info.DriveRoot)) drive = info.DriveRoot;
            }
            _vmLoadingChips = true;
            for (int i = 0; i < _vmChips.Length; i++)
            {
                if (_vmChips[i] != null) _vmChips[i].Checked = VmSizes[i] == sel;
            }
            _vmInitGB.SetValueSilent(initGb);
            _vmMaxGB.SetValueSilent(maxGb);
            _vmLoadingChips = false;
            _vmSelected = sel;
            _vmSelectedDrive = drive;
            _vmUserPicked = false;
            ResetVmDriveChips(info);
            UpdateVmControls();
        }

        private void SyncDriveChips(VirtualMemoryInfo info)
        {
            if (info != null && info.QueryOk) ResetVmDriveChips(info);
        }

        /// <summary>Rebuild the per-drive radio chips inside _vmDrivePanel from the cached VirtualMemoryInfo.</summary>
        private void ResetVmDriveChips(VirtualMemoryInfo info)
        {
            _vmLoadingChips = true;
            try
            {
                for (int i = 0; i < _vmDriveChips.Count; i++)
                {
                    try
                    {
                        _vmDriveChips[i].CheckedChanged -= OnVmDriveChanged;
                        _vmDrivePanel.Controls.Remove(_vmDriveChips[i]);
                        _vmDriveChips[i].Dispose();
                    }
                    catch (Exception) { }
                }
                _vmDriveChips.Clear();
                if (info != null && info.QueryOk && info.Drives != null)
                {
                    for (int i = 0; i < info.Drives.Length; i++)
                    {
                        VirtualMemoryDrive d = info.Drives[i];
                        if (d == null || string.IsNullOrEmpty(d.Root)) continue;
                        ChipOption chip = new ChipOption();
                        string txt = string.IsNullOrEmpty(d.DisplayText)
                            ? ((string.IsNullOrEmpty(d.Label) ? d.Root : d.Label) + "  剩余 " + (d.FreeBytes / 1073741824.0).ToString("0.0", CultureInfo.InvariantCulture) + " / " + (d.TotalBytes / 1073741824.0).ToString("0.0", CultureInfo.InvariantCulture) + " GB")
                            : d.DisplayText;
                        if (d.IsSystemDrive && txt.IndexOf("系统盘", StringComparison.Ordinal) < 0) txt += " · 系统盘";
                        chip.Text = txt;
                        chip.Tag = d.Root;
                        chip.AccessibleName = "虚拟内存所在盘：" + txt;
                        chip.AccessibleDescription = d.HasPageFile ? "当前页面文件所在磁盘" : "可将页面文件设置到该固定磁盘";
                        chip.CheckedChanged += OnVmDriveChanged;
                        _vmDriveChips.Add(chip);
                        _vmDrivePanel.Controls.Add(chip);
                    }
                }
                for (int i = 0; i < _vmDriveChips.Count; i++)
                {
                    _vmDriveChips[i].Checked = SameRoot(Convert.ToString(_vmDriveChips[i].Tag, CultureInfo.InvariantCulture) ?? "", _vmSelectedDrive);
                }
            }
            finally { _vmLoadingChips = false; }
        }

        private bool VmCustomReady()
        {
            if (_vmSelected != VmCustomTag) return true;
            if (_vmInitGB.Value < 1 || _vmInitGB.Value > 64) return false;
            if (_vmMaxGB.Value < 1 || _vmMaxGB.Value > 64) return false;
            return _vmInitGB.Value <= _vmMaxGB.Value;
        }

        private void UpdateVmControls()
        {
            if (_vmApplyBtn == null) return;
            bool elevated = Host.IsElevatedUi;
            bool hasTarget = _vmSelected != VmNoneTag;
            bool driveOk = _vmSelected == 0 || !string.IsNullOrEmpty(_vmSelectedDrive);
            bool canApply = elevated && !_vmApplying && hasTarget && driveOk && VmCustomReady();
            if (_vmApplyBtn.Enabled != canApply) _vmApplyBtn.Enabled = canApply;
            if (_vmApplyBtn.Loading != _vmApplying) _vmApplyBtn.Loading = _vmApplying;
            string txt = _vmApplying ? "正在应用…" : "应用虚拟内存设置";
            if (_vmApplyBtn.Text != txt) _vmApplyBtn.Text = txt;
            bool customEditable = !_vmApplying && _vmSelected == VmCustomTag;
            if (_vmInitGB.Enabled != customEditable) _vmInitGB.Enabled = customEditable;
            if (_vmMaxGB.Enabled != customEditable) _vmMaxGB.Enabled = customEditable;
            bool drivesEnabled = !_vmApplying && _vmSelected != 0 && _vmSelected != VmNoneTag;
            for (int i = 0; i < _vmDriveChips.Count; i++)
            {
                if (_vmDriveChips[i] != null && _vmDriveChips[i].Enabled != drivesEnabled) _vmDriveChips[i].Enabled = drivesEnabled;
            }
        }

        private void OnVmChipChanged(object sender, EventArgs e)
        {
            if (_vmLoadingChips) return;
            ChipOption chip = sender as ChipOption;
            if (chip == null || !chip.Checked) return;
            int newSel = (int)chip.Tag;
            _vmSelected = newSel;
            _vmUserPicked = true;
            _vmResultText = "";
            if (newSel == VmCustomTag)
            {
                if (_vmInitGB.Value < 1) _vmInitGB.SetValueSilent(8);
                if (_vmMaxGB.Value < _vmInitGB.Value) _vmMaxGB.SetValueSilent(_vmInitGB.Value);
            }
            else if (newSel > 0)
            {
                // A fixed preset means initial = maximum = newSel; reflect it in the (disabled) custom steppers
                // immediately instead of leaving stale custom values on screen next to the selected preset.
                int presetGb = newSel / 1024;
                _vmInitGB.SetValueSilent(presetGb);
                _vmMaxGB.SetValueSilent(presetGb);
            }
            UpdateVmControls();
            BuildContent();
            ApplyScroll();
            Invalidate();
        }

        private void OnVmDriveChanged(object sender, EventArgs e)
        {
            if (_vmLoadingChips) return;
            ChipOption chip = sender as ChipOption;
            if (chip == null || !chip.Checked) return;
            _vmSelectedDrive = Convert.ToString(chip.Tag, CultureInfo.InvariantCulture) ?? "";
            _vmUserPicked = true;
            _vmResultText = "";
            UpdateVmControls();
            BuildContent();
            ApplyScroll();
            Invalidate();
        }

        private void OnVmStepperChanged(object sender, EventArgs e)
        {
            if (_vmLoadingChips) return;
            _vmLoadingChips = true;
            try
            {
                if (ReferenceEquals(sender, _vmInitGB) && _vmInitGB.Value > _vmMaxGB.Value) _vmMaxGB.SetValueSilent(_vmInitGB.Value);
                if (ReferenceEquals(sender, _vmMaxGB) && _vmMaxGB.Value < _vmInitGB.Value) _vmInitGB.SetValueSilent(_vmMaxGB.Value);
                if (_vmSelected != VmCustomTag)
                {
                    _vmSelected = VmCustomTag;
                    for (int i = 0; i < _vmChips.Length; i++)
                    {
                        if (_vmChips[i] != null) _vmChips[i].Checked = VmSizes[i] == VmCustomTag;
                    }
                }
            }
            finally { _vmLoadingChips = false; }
            _vmUserPicked = true;
            _vmResultText = "";
            UpdateVmControls();
            Invalidate();
        }

        private void OnVmApplyClick(object sender, EventArgs e)
        {
            if (_vmApplying) return;
            _vmResultOk = false;
            if (_vmSelected == VmNoneTag)
            {
                _vmResultText = "当前配置未能匹配预设；请先选择预设或“自定义”后再应用。";
                BuildContent(); ApplyScroll(); Invalidate();
                return;
            }
            if (_vmSelected == VmCustomTag && !VmCustomReady())
            {
                _vmResultText = "自定义大小无效：初始须不大于最大，且均为 1–64 GB。";
                BuildContent(); ApplyScroll(); Invalidate();
                return;
            }
            if (!Host.IsElevatedUi)
            {
                _vmResultText = "需要管理员权限：请在简洁页开启“管理员模式”（或右键以管理员身份运行）后再设置虚拟内存。";
                BuildContent(); ApplyScroll(); Invalidate();
                return;
            }
            if (Host.IsCleaningUi)
            {
                _vmResultText = "正在整理内存，请稍候再应用虚拟内存设置。";
                BuildContent(); ApplyScroll(); Invalidate();
                return;
            }
            bool systemManaged = _vmSelected == 0;
            string driveRoot = "";
            int initMB = 0, maxMB = 0;
            VirtualMemoryInfo info = Host.VmInfo;
            string confirm;
            if (systemManaged)
            {
                confirm = "即将把虚拟内存设置为：系统管理（推荐）\n\n"
                    + "· 由 Windows 自动决定页面文件的盘符与大小（盘符选择已停用）\n"
                    + "· 将修改 Windows 虚拟内存（页面文件）配置，需要管理员权限\n"
                    + "· 多数情况下需要重启电脑后才会生效；本程序不会自动重启电脑\n"
                    + "· 建议不要手动设置过小，否则可能影响大型游戏或程序的运行\n\n"
                    + "确认应用该设置吗？";
            }
            else
            {
                driveRoot = _vmSelectedDrive ?? "";
                string normRoot = null, rootErr = null;
                if (string.IsNullOrEmpty(driveRoot) || !VirtualMemoryManager.TryNormalizeDriveRoot(driveRoot, out normRoot, out rootErr))
                {
                    _vmResultText = string.IsNullOrEmpty(rootErr) ? "请先选择页面文件所在盘符。" : rootErr;
                    BuildContent(); ApplyScroll(); Invalidate();
                    return;
                }
                driveRoot = normRoot;
                if (_vmSelected == VmCustomTag) { initMB = _vmInitGB.Value * 1024; maxMB = _vmMaxGB.Value * 1024; }
                else { initMB = _vmSelected; maxMB = _vmSelected; }
                bool movingDrive = false;
                if (info != null && info.QueryOk && info.PageFilePaths != null)
                {
                    for (int i = 0; i < info.PageFilePaths.Length; i++)
                    {
                        string oldRoot = "";
                        try { oldRoot = Path.GetPathRoot(info.PageFilePaths[i]); } catch (Exception) { }
                        if (!string.IsNullOrEmpty(oldRoot) && !SameRoot(oldRoot, driveRoot)) { movingDrive = true; break; }
                    }
                }
                confirm = "即将把虚拟内存设置为：\n"
                    + "· 目标盘符：" + driveRoot.TrimEnd('\\') + "（页面文件 " + driveRoot + "pagefile.sys）\n"
                    + "· 初始大小：" + (initMB / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " GB（" + initMB + " MB）\n"
                    + "· 最大大小：" + (maxMB / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " GB（" + maxMB + " MB）\n"
                    + (movingDrive ? "· 将移除其他盘符上的旧页面文件设置（换盘后不会保留多份页面文件）\n" : "")
                    + "\n"
                    + "· 将修改 Windows 虚拟内存（页面文件）配置，需要管理员权限\n"
                    + "· 多数情况下需要重启电脑后才会生效；本程序不会自动重启电脑\n"
                    + "· 建议不要设置过小，否则可能影响大型游戏或程序的运行；磁盘空间需充足\n\n"
                    + "确认应用该设置吗？";
            }
            try
            {
                if (MessageBox.Show(this, confirm, "修改虚拟内存设置", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
            }
            catch (Exception) { return; }
            _vmApplying = true;
            _vmResultText = "";
            _vmResultOk = false;
            UpdateVmControls();
            BuildContent(); ApplyScroll(); Invalidate();
            bool chosenSystem = systemManaged;
            int chosenInit = initMB, chosenMax = maxMB;
            string chosenDrive = driveRoot;
            Thread t = new Thread(delegate()
            {
                VirtualMemoryApplyResult res = null;
                VirtualMemoryInfo refreshed = null;
                try
                {
                    if (chosenSystem) res = VirtualMemoryManager.ApplySystemManaged();
                    else res = VirtualMemoryManager.ApplyCustom(chosenInit, chosenMax, chosenDrive);
                }
                catch (Exception ex)
                {
                    res = new VirtualMemoryApplyResult();
                    res.Success = false;
                    res.Message = "应用虚拟内存设置失败：" + ex.Message;
                }
                try { refreshed = VirtualMemoryManager.GetInfo(true); } catch (Exception) { }
                try { BeginInvoke(new MethodInvoker(delegate() { OnVmApplyFinished(res, refreshed); })); }
                catch (Exception) { _vmApplying = false; }
            });
            t.IsBackground = true;
            t.Name = "MemGuard.UI.VirtualMemory";
            t.Start();
        }

        private void OnVmApplyFinished(VirtualMemoryApplyResult res, VirtualMemoryInfo info)
        {
            _vmApplying = false;
            bool ok = res != null && res.Success;
            bool reboot = res != null && res.RebootRequired;
            string msg = (res != null && !string.IsNullOrEmpty(res.Message)) ? res.Message : (ok ? "已应用虚拟内存设置。" : "应用虚拟内存设置失败。");
            _vmResultText = msg + (reboot ? "（需要重启电脑后生效；本程序不会自动重启）" : "");
            _vmResultOk = ok;
            _vmKeepSelection = true;
            _vmUserPicked = true;
            if (info != null) Host.SetVmInfo(info);
            if (_vmPresetPanel != null && !_vmPresetPanel.IsDisposed) { UpdateVmControls(); BuildContent(); ApplyScroll(); Invalidate(); }
            try
            {
                string box = msg + (reboot ? "\n\n提示：修改通常需要重启电脑后才会生效；本程序不会自动重启电脑。" : "");
                MessageBox.Show(this, box, ok ? "虚拟内存设置已应用" : "虚拟内存设置失败", MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            }
            catch (Exception) { }
            if (_vmPresetPanel != null && !_vmPresetPanel.IsDisposed) { BuildContent(); ApplyScroll(); Invalidate(); }
        }
        // ---- Activation & loading ----
        protected override void OnActivated()
        {
            SyncThemeSwatches();
            if (!_loadedOnce && !_layoutOk) ComputePageLayout();
            if (!_loadedOnce)
            {
                _loadedOnce = true;
                LoadInitial();
            }
            try { Host.EnsureVmInfo(false); } catch (Exception) { }
            _vmKeepSelection = false;
            _vmUserPicked = false;
            if (!_vmApplying) RefreshVmStateFromInfo();
            UpdateVmControls();
            SyncAutoUpdateCheckFromEngine();
            ComputePageLayout();
        }

        private void LoadInitial()
        {
            AppConfig cfg = null;
            try
            {
                cfg = Host.Engine.GetConfig();
            }
            catch (Exception ex)
            {
                UiLog.Error("读取设置失败", ex);
                try { cfg = Host.Engine.GetDefaultConfig(); } catch (Exception) { }
                if (cfg == null) cfg = AppConfig.CreateDefault();
                SetFeedback("读取当前设置失败，已显示默认值：" + ex.Message, FeedbackKind.Error, 0);
            }
            LoadForm(cfg);
            _startupMessage = "";
        }

        private void RefreshAutoStartToggle()
        {
            bool installed = false;
            try { installed = SystemIntegration.IsStartupInstalled(); } catch (Exception) { }
            _loadingStartup = true;
            _autoStart.Checked = installed;
            _loadingStartup = false;
        }

        private static string JoinNames(string[] names)
        {
            if (names == null || names.Length == 0) return "";
            return string.Join(", ", names);
        }

        private void LoadForm(AppConfig cfg)
        {
            if (cfg == null) cfg = AppConfig.CreateDefault();
            _loading = true;
            try
            {
                _officeInterval.SetValueSilent(cfg.OfficeIntervalMinutes);
                _gameInterval.SetValueSilent(cfg.GameIntervalMinutes);
                _cooldown.SetValueSilent(cfg.ThresholdCooldownSeconds);
                _officeThreshold.SetValueSilent(cfg.OfficeThresholdPercent);
                _gameThreshold.SetValueSilent(cfg.GameThresholdPercent);
                _criticalThreshold.SetValueSilent(cfg.CriticalThresholdPercent);
                _minAvail.SetValueSilent(cfg.MinAvailableMB);
                _criticalMinAvail.SetValueSilent(cfg.CriticalMinAvailableMB);
                bool interval = cfg.TriggerMode == "interval";
                _modeSmart.Checked = !interval;
                _modeInterval.Checked = interval;
                _preGameClean.Checked = cfg.PreGameClean;
                _autoDetectGames.Checked = cfg.AutoDetectGames;
                _allowTrimGames.Checked = cfg.AllowTrimGameProcesses;
                _startMinimized.Checked = cfg.StartMinimized;
                _trimSystemCache.Checked = cfg.TrimSystemCache;
                _autoUpdate.Checked = cfg.AutoUpdateCheck;
                _gameProcesses.SetTextSilent(JoinNames(cfg.GameProcesses));
                _extraExcluded.SetTextSilent(JoinNames(cfg.ExtraExcluded));
                _focusApps.SetTextSilent(JoinNames(cfg.FocusApps));
                RefreshAutoStartToggle();
            }
            finally
            {
                _loading = false;
            }
        }

        private AppConfig CollectForm()
        {
            AppConfig cfg = Host.Engine.GetConfig();
            cfg.TriggerMode = _modeInterval.Checked ? "interval" : "smart";
            cfg.OfficeIntervalMinutes = _officeInterval.Value;
            cfg.GameIntervalMinutes = _gameInterval.Value;
            cfg.ThresholdCooldownSeconds = _cooldown.Value;
            cfg.OfficeThresholdPercent = _officeThreshold.Value;
            cfg.GameThresholdPercent = _gameThreshold.Value;
            cfg.CriticalThresholdPercent = _criticalThreshold.Value;
            cfg.MinAvailableMB = _minAvail.Value;
            cfg.CriticalMinAvailableMB = _criticalMinAvail.Value;
            cfg.PreGameClean = _preGameClean.Checked;
            cfg.AutoDetectGames = _autoDetectGames.Checked;
            cfg.AllowTrimGameProcesses = _allowTrimGames.Checked;
            cfg.StartMinimized = _startMinimized.Checked;
            cfg.TrimSystemCache = _trimSystemCache.Checked;
            cfg.AutoUpdateCheck = _autoUpdate.Checked;
            cfg.GameProcesses = new string[] { _gameProcesses.Text ?? "" };
            cfg.ExtraExcluded = new string[] { _extraExcluded.Text ?? "" };
            cfg.FocusApps = new string[] { _focusApps.Text ?? "" };
            return cfg;
        }

        private void OnFieldChanged(object sender, EventArgs e)
        {
            if (_loading) return;
            SetFeedback("有未保存的更改，点击“保存设置”后生效", FeedbackKind.Dirty, 0);
        }

        private void OnSaveClick(object sender, EventArgs e)
        {
            try
            {
                AppConfig cfg = CollectForm();
                Host.Engine.ApplyConfig(cfg);
                AppConfig actual = Host.Engine.GetConfig();
                LoadForm(actual);
                _startupMessage = "";
                BuildContent();
                ApplyScroll();
                SetFeedback("已保存，立即生效", FeedbackKind.Saved, 2800);
                Invalidate();
            }
            catch (Exception ex)
            {
                UiLog.Error("保存设置失败", ex);
                SetFeedback("保存失败：" + ex.Message, FeedbackKind.Error, 0);
            }
        }

        private void OnResetClick(object sender, EventArgs e)
        {
            try
            {
                AppConfig def = Host.Engine.GetDefaultConfig();
                LoadForm(def);
                _startupMessage = "";
                BuildContent();
                ApplyScroll();
                SetFeedback("已填入推荐默认值，点击保存后生效", FeedbackKind.Defaults, 0);
                Invalidate();
            }
            catch (Exception ex)
            {
                UiLog.Error("读取推荐默认值失败", ex);
                SetFeedback("读取推荐默认值失败：" + ex.Message, FeedbackKind.Error, 0);
            }
        }

        private void OnAutoUpdateToggled(object sender, EventArgs e)
        {
            if (_loading) return;
            bool enable = _autoUpdate.Checked;
            try
            {
                Host.SetStartupUpdateCheckEnabled(enable);
                SetFeedback(enable ? "已开启启动时自动检测更新（每次启动检测一次）" : "已关闭启动时自动检测更新（仍可手动检测）", FeedbackKind.Saved, 2800);
                Invalidate();
            }
            catch (Exception ex)
            {
                UiLog.Error("保存启动自动检测更新设置失败", ex);
                try { _loading = true; _autoUpdate.Checked = !enable; _loading = false; } catch (Exception) { }
                SetFeedback("保存失败：" + ex.Message, FeedbackKind.Error, 0);
            }
        }

        internal void SyncAutoUpdateCheckFromEngine()
        {
            try
            {
                bool enable = Host.Engine.GetConfig().AutoUpdateCheck;
                if (_autoUpdate.Checked == enable) return;
                _loading = true;
                try { _autoUpdate.Checked = enable; } finally { _loading = false; }
                Invalidate();
            }
            catch (Exception) { }
        }

        private void OnAutoStartToggled(object sender, EventArgs e)
        {
            if (_loadingStartup || _loading) return;
            bool want = _autoStart.Checked;
            StartupResult res = null;
            try
            {
                if (want) res = SystemIntegration.InstallStartup(Application.ExecutablePath);
                else res = SystemIntegration.UninstallStartup();
            }
            catch (Exception ex)
            {
                res = new StartupResult();
                res.Success = false;
                res.Message = "操作失败：" + ex.Message;
            }
            bool installed = false;
            try { installed = SystemIntegration.IsStartupInstalled(); } catch (Exception) { }
            _loadingStartup = true;
            _autoStart.Checked = installed;
            _loadingStartup = false;
            bool ok = res != null && res.Success && installed == want;
            _startupOk = ok;
            if (res != null && !string.IsNullOrEmpty(res.Message)) _startupMessage = res.Message;
            else _startupMessage = ok ? (want ? "已开启开机自动启动" : "已取消开机自动启动") : "开机自动启动设置未生效";
            if (!ok && res != null && !string.IsNullOrEmpty(res.Message))
            {
                try { MessageBox.Show(this, res.Message, "开机自启动设置失败", MessageBoxButtons.OK, MessageBoxIcon.Warning); } catch (Exception) { }
            }
            BuildContent();
            ApplyScroll();
            Invalidate();
        }

        private void OnOpenDataDir(object sender, EventArgs e)
        {
            try
            {
                string dir = Host.Engine.DataDir;
                if (string.IsNullOrEmpty(dir)) dir = AppPaths.DataDir;
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\""));
                SetFeedback("已打开数据目录", FeedbackKind.Default, 2200);
            }
            catch (Exception ex)
            {
                UiLog.Error("打开数据目录失败", ex);
                SetFeedback("打开数据目录失败：" + ex.Message, FeedbackKind.Error, 0);
            }
        }


        private void OnOpenProject(object sender, EventArgs e)
        {
            string err;
            if (!UpdateChecker.TryOpenUrl(UpdateChecker.ProjectUrl, out err))
            {
                _updateStatus = "无法打开浏览器：" + err + "。请手动访问 " + UpdateChecker.ProjectUrl;
                _updateError = true;
                _updateHasNew = false;
                BuildContent();
                ApplyScroll();
                Invalidate();
            }
        }

        private void OnCheckUpdateClick(object sender, EventArgs e)
        {
            if (_updateBusy) return;
            _updateBusy = true;
            _updateError = false;
            _updateHasNew = false;
            _updateStatus = "正在检测更新…（仅访问 GitHub Releases，最多等待约 10 秒）";
            _btnCheckUpdate.Enabled = false;
            BuildContent();
            ApplyScroll();
            Invalidate();
            try
            {
                ThreadPool.QueueUserWorkItem(delegate(object state)
                {
                    UpdateCheckResult res;
                    try { res = UpdateChecker.Check(UpdateChecker.CurrentVersion); }
                    catch (Exception ex)
                    {
                        res = new UpdateCheckResult();
                        res.CurrentVersion = UpdateChecker.CurrentVersion;
                        res.Error = string.IsNullOrEmpty(ex.Message) ? "未知错误" : ex.Message;
                    }
                    try
                    {
                        if (IsDisposed || !IsHandleCreated) return;
                        BeginInvoke((MethodInvoker)delegate { ApplyUpdateResult(res); });
                    }
                    catch (Exception) { }
                });
            }
            catch (Exception ex)
            {
                UpdateCheckResult fail = new UpdateCheckResult();
                fail.CurrentVersion = UpdateChecker.CurrentVersion;
                fail.Error = string.IsNullOrEmpty(ex.Message) ? "无法启动后台检测" : ex.Message;
                ApplyUpdateResult(fail);
            }
        }

        private void ApplyUpdateResult(UpdateCheckResult res)
        {
            if (IsDisposed) return;
            _updateBusy = false;
            _updateHasNew = res != null && res.Success && res.HasUpdate;
            _updateError = res == null || !res.Success;
            _updateStatus = UpdateChecker.FormatStatus(res);
            _btnCheckUpdate.Enabled = true;
            try
            {
                BuildContent();
                ApplyScroll();
                Invalidate();
            }
            catch (Exception ex) { UiLog.Error("刷新更新检测结果失败", ex); }
            if (res != null && res.Success && res.HasUpdate)
            {
                UpdateDialog.Show(Host, res);
            }
        }

        // ---- Feedback ----
        private void SetFeedback(string text, FeedbackKind kind, int autoClearMs)
        {
            _feedbackText = text ?? "";
            _feedbackKind = kind;
            if (_feedbackTimer == null)
            {
                _feedbackTimer = new System.Windows.Forms.Timer();
                _feedbackTimer.Tick += OnFeedbackTimer;
            }
            _feedbackTimer.Stop();
            if (autoClearMs > 0)
            {
                _feedbackTimer.Interval = autoClearMs;
                _feedbackTimer.Start();
            }
            Invalidate();
        }

        private void OnFeedbackTimer(object sender, EventArgs e)
        {
            _feedbackTimer.Stop();
            _feedbackKind = FeedbackKind.Default;
            _feedbackText = _regularHint;
            Invalidate();
        }

        // ---- Wheel & scrollbar ----
        public bool HandleWheel(int delta)
        {
            float max = MaxScroll();
            if (max <= 0.01f) return false;
            _scrollAnimTo = float.NaN; // user takes over: stop any programmatic jump
            ScrollTo(_scrollOffset - (delta / 120f) * 76f);
            return true;
        }

        private float MaxScroll()
        {
            float viewH = _scroll.Height / Theme.S;
            float m = _contentH - viewH;
            return m > 0f ? m : 0f;
        }

        private void MarkScrollActive()
        {
            _scrollActiveUntilTicks = DateTime.UtcNow.Ticks + 2500000L; // 250 ms
        }

        private void OnApplyTimerTick(object sender, EventArgs e)
        {
            if (_applyTimer == null) return;
            _applyTimer.Stop();
            ApplyScrollPositions();
            if (_cacheDeferred)
            {
                if (_cacheDirty && DateTime.UtcNow.Ticks < _scrollActiveUntilTicks) _applyTimer.Start();
                else { _cacheDeferred = false; if (_cacheDirty) _scroll.Invalidate(); }
            }
        }

        private void ScheduleApplyPositions()
        {
            if (_applyTimer == null) { ApplyScrollPositions(); return; }
            if (!_applyTimer.Enabled) _applyTimer.Start();
        }

        /// <summary>Wheel/drag path: update only the offset and repaint the cached slice immediately; real child controls are moved at most once per 15 ms timer tick.</summary>
        private void ScrollTo(float value)
        {
            float max = MaxScroll();
            if (value < 0f) value = 0f;
            if (value > max) value = max;
            if (Math.Abs(value - _scrollOffset) < 0.01f) return;
            _scrollOffset = value;
            MarkScrollActive();
            _scroll.Invalidate();
            ScheduleApplyPositions();
        }

        /// <summary>Smoothly scrolls to a logical offset after the page entrance finishes (instant when motion is reduced). Wheel/drag input cancels it.</summary>
        private void ScrollToAnimated(float value)
        {
            float max = MaxScroll();
            if (value < 0f) value = 0f;
            if (value > max) value = max;
            if (Animator.Reduced || Math.Abs(value - _scrollOffset) < 0.5f)
            {
                _scrollAnimTo = float.NaN;
                ScrollTo(value);
                return;
            }
            _scrollAnimFrom = _scrollOffset;
            _scrollAnimTo = value;
            _scrollAnimT = 0f;
            Animator.Kick();
        }

        protected override void OnOwnAnimFrame(float dt)
        {
            if (float.IsNaN(_scrollAnimTo)) return;
            // The host hides child controls during the 0.30s page entrance, so let it finish before scrolling the real content.
            if (Entering) return;
            _scrollAnimT += dt / 0.38f;
            if (_scrollAnimT >= 1f)
            {
                float target = _scrollAnimTo;
                _scrollAnimTo = float.NaN;
                ScrollTo(target);
                return;
            }
            ScrollTo(_scrollAnimFrom + (_scrollAnimTo - _scrollAnimFrom) * Ease.InOut(_scrollAnimT));
            Animator.Kick();
        }

        /// <summary>Full sync after BuildContent / resize / VM refresh: clamp the offset, place and cull all child controls, repaint the cached slice.</summary>
        private void ApplyScroll()
        {
            float viewH = _scroll.Height / Theme.S;
            float max = Math.Max(0f, _contentH - viewH);
            if (_scrollOffset > max) _scrollOffset = max;
            if (_scrollOffset < 0f) _scrollOffset = 0f;
            ApplyScrollPositions();
            _scroll.Invalidate();
        }

        private void ApplyScrollPositions()
        {
            if (_scroll == null || _scroll.IsDisposed || _scroll.Height <= 0) return;
            float viewH = _scroll.Height / Theme.S;
            float max = Math.Max(0f, _contentH - viewH);
            if (_scrollOffset > max) _scrollOffset = max;
            if (_scrollOffset < 0f) _scrollOffset = 0f;
            _scroll.SuspendLayout();
            try
            {
                for (int i = 0; i < _controls.Count; i++)
                {
                    Control c = _controls[i];
                    if (c == null || c.IsDisposed) continue;
                    RectangleF r;
                    if (!_rects.TryGetValue(c, out r))
                    {
                        if (c.Visible) c.Visible = false;
                        continue;
                    }
                    float topL = r.Y - _scrollOffset;
                    bool visible = topL + r.Height > -40f && topL < viewH + 40f;
                    if (visible)
                    {
                        int x = Theme.Px(r.X);
                        int y = Theme.Px(topL);
                        int w = Math.Max(1, Theme.Px(r.Width));
                        int h = Math.Max(1, Theme.Px(r.Height));
                        if (c.Left != x) c.Left = x;
                        if (c.Top != y) c.Top = y;
                        if (c.Width != w) c.Width = w;
                        if (c.Height != h) c.Height = h;
                    }
                    if (c.Visible != visible) c.Visible = visible;
                }
            }
            finally { _scroll.ResumeLayout(false); }
        }

        private void OnScrollMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || MaxScroll() <= 0.01f) return;
            float lx = e.X / Theme.S, ly = e.Y / Theme.S;
            float viewW = _scroll.Width / Theme.S;
            float tx = viewW - 11f;
            if (lx < tx - 8f || lx > tx + 14f) return;
            if (ly < _sbTrackTop || ly > _sbTrackTop + _sbTrackH) return;
            _scrollAnimTo = float.NaN;
            _dragThumb = true;
            if (ly >= _sbThumbY && ly <= _sbThumbY + _sbThumbH) _dragGrab = ly - _sbThumbY;
            else
            {
                _dragGrab = _sbThumbH / 2f;
                float max = MaxScroll();
                if (_sbTrackH - _sbThumbH > 0.5f) ScrollTo((ly - _dragGrab - _sbTrackTop) / (_sbTrackH - _sbThumbH) * max);
            }
            _scroll.Capture = true;
            _scroll.Invalidate();
        }

        private void OnScrollMouseMove(object sender, MouseEventArgs e)
        {
            if (!_dragThumb || e.Button != MouseButtons.Left) return;
            float ly = e.Y / Theme.S;
            float max = MaxScroll();
            if (max <= 0f || _sbTrackH - _sbThumbH <= 0.5f) return;
            ScrollTo((ly - _dragGrab - _sbTrackTop) / (_sbTrackH - _sbThumbH) * max);
        }

        private void OnScrollMouseUp(object sender, MouseEventArgs e)
        {
            if (_dragThumb)
            {
                _dragThumb = false;
                _scroll.Capture = false;
                MarkScrollActive();
                ApplyScrollPositions();
                _scroll.Invalidate();
            }
        }

        // ---- Large rendering cache lifetime ----
        /// <summary>Frees the full scroll-content bitmap (several MB) when settings is left or hidden; EnsureContentCache rebuilds it on demand.</summary>
        private void ReleaseContentCache()
        {
            try
            {
                if (_cacheBmp != null) { _cacheBmp.Dispose(); _cacheBmp = null; }
                _cacheDirty = true;
                _cacheDeferred = false;
                _cacheThemeId = "";
            }
            catch (Exception) { }
        }

        protected override void OnDeactivated()
        {
            _scrollAnimTo = float.NaN;
            ReleaseContentCache();
            base.OnDeactivated();
        }

        public override void OnHostHidden()
        {
            _scrollAnimTo = float.NaN;
            ReleaseContentCache();
        }

        // ---- Page layout ----
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (Width <= 0 || Height <= 0) return;
            _scrollAnimTo = float.NaN;
            ComputePageLayout();
        }

        private void ComputePageLayout()
        {
            if (Width <= 0 || Height <= 0) return;
            float w = ClientSize.Width / Theme.S;
            float h = ClientSize.Height / Theme.S;
            float cwPage = Math.Min(w - 44f, 900f);
            if (cwPage < 320f) cwPage = Math.Max(200f, w - 44f);
            _cw = cwPage;
            _x0 = (w - _cw) / 2f;
            _banner = !Host.IsElevatedUi;
            float top = 14f;
            _bannerTop = top + 54f + 6f;
            _viewY = top + 54f + (_banner ? 6f + 30f + 10f : 12f);
            _footerY = h - 12f - 54f;
            float viewH = Math.Max(60f, _footerY - 10f - _viewY);
            _scroll.Bounds = Theme.R(_x0, _viewY, _cw, viewH);

            int bh = Theme.Px(38f);
            int by = Theme.Px(_footerY + (54f - 38f) / 2f);
            int saveW = Theme.Px(114f), resetW = Theme.Px(122f), gap = Theme.Px(8f), rightPad = Theme.Px(12f);
            int right = Theme.Px(_x0 + _cw) - rightPad;
            _save.Bounds = new Rectangle(right - saveW, by, saveW, bh);
            _reset.Bounds = new Rectangle(right - saveW - gap - resetW, by, resetW, bh);
            _footerTextW = Math.Max(60f, _cw - 18f - 26f - (saveW + resetW + gap) / Theme.S - 26f);
            _layoutOk = true;
            BuildContent();
            ApplyScroll();
            Invalidate();
        }

        internal void ScrollToVmForTest()
        {
            try
            {
                BuildContent(); ApplyScroll();
                RectangleF r;
                if (_rects.TryGetValue(_vmPresetPanel, out r))
                {
                    float target = Math.Max(0f, r.Y - 104f);
                    ScrollTo(Math.Min(target, MaxScroll()));
                    ApplyScrollPositions();
                    Invalidate();
                }
            }
            catch (Exception) { }
        }

        /// <summary>Scroll the settings list so the virtual-memory card header is visible (sidebar jump target); animated, and delayed until the page entrance finishes.</summary>
        internal void ScrollToVmCard()
        {
            try
            {
                if (!_layoutOk) ComputePageLayout();
                BuildContent(); ApplyScroll();
                float target = Math.Max(0f, _vmCardTop - 6f);
                ScrollToAnimated(target);
            }
            catch (Exception) { }
        }

        internal void ScrollToBottomForTest()
        {
            try { BuildContent(); ApplyScroll(); ScrollTo(MaxScroll()); ApplyScrollPositions(); Invalidate(); } catch (Exception) { }
        }

        private Graphics MeasureGraphics()
        {
            try { return _scroll.CreateGraphics(); }
            catch (Exception)
            {
                try { return Graphics.FromHwnd(IntPtr.Zero); } catch (Exception) { return null; }
            }
        }

        // ---- Content building helpers ----
        private void SetControlRect(Control c, float x, float y, float w, float h)
        {
            _rects[c] = new RectangleF(x, y, w, h);
        }

        private void OpText(List<Action<Graphics>> body, string text, float x, float y, float px, FontStyle style, Color color)
        {
            Font f = Theme.F(px, style);
            body.Add(delegate(Graphics g) { Theme.Draw(g, text, f, color, x, y); });
        }

        private void OpEllipsis(List<Action<Graphics>> body, string text, float x, float y, float w, float h, float px, FontStyle style, Color color, StringAlignment align)
        {
            Font f = Theme.F(px, style);
            body.Add(delegate(Graphics g) { Theme.DrawEllipsis(g, text, f, color, new RectangleF(x, y, w, h), align); });
        }

        private void OpCard(List<Action<Graphics>> ops, float x, float y, float w, float h)
        {
            ops.Add(delegate(Graphics g) { Theme.DrawCard(g, new RectangleF(x, y, w, h), 15f); });
        }

        private void OpHeader(List<Action<Graphics>> ops, float x, float y, float w, IconKind icon, Color accent, string title, string desc, float reserveRight = 0f)
        {
            ops.Add(delegate(Graphics g)
            {
                Theme.FillRound(g, new RectangleF(x + 18f, y + 15f, 30f, 30f), 9f, Theme.Alpha(accent, 28));
                IconArtist.Draw(g, icon, new RectangleF(x + 25.5f, y + 22.5f, 15f, 15f), Theme.Ink(accent), 1.9f);
                Theme.Draw(g, title, Theme.F(14.5f, FontStyle.Bold), Theme.Text, x + 59f, y + 10f);
                Theme.DrawEllipsis(g, desc, Theme.F(11.2f, FontStyle.Regular), Theme.Muted, new RectangleF(x + 59f, y + 31f, Math.Max(80f, w - 59f - 18f - reserveRight), 17f), StringAlignment.Near);
            });
        }

        private float OpStepRow(List<Action<Graphics>> body, float y, float x, float innerW, string label, string desc, Stepper ctl)
        {
            float rowH = 52f;
            body.Add(delegate(Graphics g)
            {
                Theme.Draw(g, label, Theme.F(13f, FontStyle.Regular), Theme.Text, x, y + 7f);
                Theme.DrawEllipsis(g, desc, Theme.F(11f, FontStyle.Regular), Theme.Muted, new RectangleF(x, y + 26f, innerW - 196f, 16f), StringAlignment.Near);
                Theme.HLine(g, x, x + innerW, y + rowH - 3f, Theme.RowSep);
            });
            SetControlRect(ctl, x + innerW - 176f, y + 8f, 176f, 34f);
            return y + rowH;
        }

        private float OpToggleRow(List<Action<Graphics>> body, float y, float x, float innerW, string label, string desc, ToggleSwitch tgl, Color labelColor)
        {
            float rowH = 46f;
            body.Add(delegate(Graphics g)
            {
                Theme.Draw(g, label, Theme.F(13f, FontStyle.Regular), labelColor, x, y + 5f);
                Theme.DrawEllipsis(g, desc, Theme.F(11f, FontStyle.Regular), Theme.Muted, new RectangleF(x, y + 24f, innerW - 64f, 16f), StringAlignment.Near);
            });
            SetControlRect(tgl, x + innerW - 46f, y + 10f, 46f, 26f);
            return y + rowH + 4f;
        }

        private float OpNote(List<Action<Graphics>> body, Graphics g, float y, float x, float w, string text)
        {
            Font f = Theme.F(10.9f, FontStyle.Regular);
            List<string> lines = Theme.Wrap(g, text, f, w - 50f);
            float lineH = 15.5f;
            float h = lines.Count * lineH + 14f;
            body.Add(delegate(Graphics gl)
            {
                Theme.FillRound(gl, new RectangleF(x, y, w, h), 9f, Theme.Surface);
                Theme.StrokeRound(gl, new RectangleF(x + 0.5f, y + 0.5f, w - 1f, h - 1f), 9f, Theme.Border, 1f);
                IconArtist.Draw(gl, IconKind.Info, new RectangleF(x + 13f, y + 8f, 13f, 13f), Theme.Ink(Theme.Accent3), 1.8f);
                for (int i = 0; i < lines.Count; i++) Theme.Draw(gl, lines[i], f, Theme.Muted, x + 34f, y + 7f + i * lineH);
            });
            return y + h;
        }

        // ---- Content ----
        private void BuildContent()
        {
            if (_scroll.Width <= 0 || _scroll.Height <= 0) return;
            _ops.Clear();
            _rects.Clear();
            _cacheDirty = true;
            float viewW = _scroll.Width / Theme.S;
            float cw = Math.Min(viewW - 18f, 900f);
            if (cw < 300f) cw = Math.Max(200f, viewW - 18f);
            _contentW = cw;
            float x = 0f;
            float pad = 18f;
            float innerX = x + pad;
            float innerW = cw - pad * 2f;
            float cy = 2f;
            Graphics g = MeasureGraphics();
            if (g == null) return;
            using (g)
            {
                // ================= Card 0: 外观（主题色板 + 模式提示） =================
                {
                    List<Action<Graphics>> body = new List<Action<Graphics>>();
                    float cardTop = cy;
                    float ry = cardTop + 56f;
                    OpText(body, "主题色", innerX, ry, 13f, FontStyle.Regular, Theme.Text);
                    OpText(body, "点击色板立即切换并保存，所有页面同步换装", innerX + 58f, ry + 2f, 10.8f, FontStyle.Regular, Theme.Dim);
                    ry += 22f;
                    float swW = innerW / 7f;
                    for (int i = 0; i < _themeSwatches.Length; i++)
                    {
                        if (_themeSwatches[i] != null) SetControlRect(_themeSwatches[i], innerX + i * swW, ry, swW, 80f);
                    }
                    ry += 86f;
                    OpText(body, "界面模式（简洁 / 专业）可在窗口顶部随时切换：简洁模式更轻松，专业模式提供全部高级功能。", innerX, ry + 2f, 10.8f, FontStyle.Regular, Theme.Muted);
                    ry += 22f;
                    float h = ry + 8f - cardTop;
                    OpCard(_ops, x, cardTop, cw, h);
                    OpHeader(_ops, x, cardTop, cw, IconKind.Drop, Theme.Accent, "外观", "挑选喜欢的主题色；切换立即生效并保存");
                    _ops.AddRange(body);
                    cy = cardTop + h + 14f;
                }

                // ================= Card 0.5: 虚拟内存 =================
                {
                    List<Action<Graphics>> body = new List<Action<Graphics>>();
                    float cardTop = cy;
                    float ry = cardTop + 56f;
                    UpdateVmControls();
                    VirtualMemoryInfo vm = Host.VmInfo;
                    bool vmOk = vm != null && vm.QueryOk;
                    if (vm == null)
                    {
                        OpText(body, "正在读取虚拟内存信息…", innerX, ry, 11.2f, FontStyle.Regular, Theme.Muted);
                        ry += 18f;
                    }
                    else if (!vmOk)
                    {
                        string vErr = string.IsNullOrEmpty(vm.Error) ? "未知错误" : vm.Error;
                        OpEllipsis(body, "读取虚拟内存信息失败：" + vErr, innerX, ry, innerW, 16f, 11.2f, FontStyle.Regular, Theme.WarningSoft, StringAlignment.Near);
                        ry += 18f;
                    }
                    else
                    {
                        string pagePath = string.IsNullOrEmpty(vm.PageFilePath) ? "（无）" : vm.PageFilePath;
                        string vMode = string.IsNullOrEmpty(vm.ModeText) ? (vm.AutomaticManaged ? "系统管理" : "自定义") : vm.ModeText;
                        int pfCount = vm.PageFileCount > 0 ? vm.PageFileCount : 1;
                        List<string> infoLines = new List<string>();
                        if (pfCount > 1)
                        {
                            infoLines.Add("当前模式：" + vMode + "　·　页面文件：" + pfCount + " 个");
                            if (vm.PageFilePaths != null)
                            {
                                int shown = Math.Min(vm.PageFilePaths.Length, 4);
                                for (int i = 0; i < shown; i++) infoLines.Add("　　" + (string.IsNullOrEmpty(vm.PageFilePaths[i]) ? "（未知路径）" : vm.PageFilePaths[i]));
                                if (vm.PageFilePaths.Length > shown) infoLines.Add("　　…另有 " + (vm.PageFilePaths.Length - shown) + " 个页面文件");
                            }
                        }
                        else
                        {
                            infoLines.Add("当前模式：" + vMode + "　·　页面文件：" + pagePath);
                        }
                        string initMax = vm.AutomaticManaged ? "由 Windows 自动管理" : (VmGb(vm.InitialMB, false) + " / " + VmGb(vm.MaximumMB, false));
                        infoLines.Add("初始 / 最大：" + initMax + "　·　已分配：" + VmGb(vm.AllocatedMB, true) + "　·　当前已用：" + VmGb(vm.CurrentUsageMB, true));
                        string freeText = vm.DriveFreeBytes > 0 ? (vm.DriveFreeBytes / 1073741824.0).ToString("0.0", CultureInfo.InvariantCulture) + " GB" : "未知";
                        infoLines.Add("峰值：" + VmGb(vm.PeakUsageMB, true) + "　·　所在盘剩余：" + freeText);
                        for (int i = 0; i < infoLines.Count; i++)
                        {
                            string il = infoLines[i];
                            float iy = ry + i * 17.5f;
                            OpEllipsis(body, il, innerX, iy, innerW, 16f, 11.2f, FontStyle.Regular, i == 0 ? Theme.TextSoft : Theme.TextSoft, StringAlignment.Near);
                        }
                        ry += infoLines.Count * 17.5f;
                    }
                    ry += 8f;
                    // --- presets (incl. 自定义) ---
                    OpText(body, "预设大小", innerX, ry, 13f, FontStyle.Regular, Theme.Text);
                    OpEllipsis(body, "系统管理最省心；预设会固定 初始=最大；要分别设置初始 / 最大请选“自定义”", innerX + 62f, ry, Math.Max(80f, innerW - 62f), 18f, 10.6f, FontStyle.Regular, Theme.Dim, StringAlignment.Near);
                    ry += 24f;
                    float panelW = innerW;
                    float px = 0f, py = 0f, rowH = 34f, chipGap = 8f;
                    Font cbf = Theme.F(11.6f, FontStyle.Bold);
                    for (int i = 0; i < _vmChips.Length; i++)
                    {
                        if (_vmChips[i] == null) continue;
                        float tw = Theme.Measure(g, VmLabels[i], cbf).Width + 52f;
                        if (tw < 76f) tw = 76f;
                        if (px > 0f && px + tw > panelW) { px = 0f; py += rowH + chipGap; }
                        _vmChips[i].Bounds = Theme.R(px, py, tw, rowH);
                        px += tw + chipGap;
                    }
                    float panelH = py + rowH;
                    SetControlRect(_vmPresetPanel, innerX, ry, panelW, panelH);
                    ry += panelH + 8f;
                    // --- custom initial / maximum (steppers enabled only when 自定义 is selected) ---
                    {
                        bool customSel = _vmSelected == VmCustomTag;
                        float stW = 132f;
                        float x2 = innerX + innerW - stW;
                        float x1 = x2 - stW - 8f;
                        OpText(body, customSel ? "自定义大小（已启用）" : "自定义大小", innerX, ry + 12f, 12.6f, FontStyle.Bold, customSel ? Theme.Text : Theme.Muted);
                        string cDesc = customSel ? "可分别设置初始 / 最大（1–64 GB，初始 ≤ 最大）" : "选择“自定义”后可分别设置初始 / 最大（1–64 GB）";
                        OpEllipsis(body, cDesc, innerX, ry + 31f, Math.Max(60f, innerW - stW * 2f - 28f), 16f, 10.8f, FontStyle.Regular, customSel ? Theme.Muted : Theme.Dim, StringAlignment.Near);
                        OpEllipsis(body, "初始大小", x1, ry, stW, 15f, 10.4f, FontStyle.Regular, customSel ? Theme.TextSoft : Theme.Dim, StringAlignment.Near);
                        OpEllipsis(body, "最大大小", x2, ry, stW, 15f, 10.4f, FontStyle.Regular, customSel ? Theme.TextSoft : Theme.Dim, StringAlignment.Near);
                        SetControlRect(_vmInitGB, x1, ry + 17f, stW, 34f);
                        SetControlRect(_vmMaxGB, x2, ry + 17f, stW, 34f);
                        ry += 17f + 34f + 10f;
                    }
                    // --- drive selection ---
                    if (vmOk && vm.Drives != null && vm.Drives.Length > 0)
                    {
                        OpText(body, "页面文件位置（盘符）", innerX, ry, 13f, FontStyle.Regular, Theme.Text);
                        string dDesc = _vmSelected == 0 ? "系统管理模式下由 Windows 决定盘符与大小；选择预设 / 自定义后可指定盘符" : "换盘会移除其他盘上的旧页面文件设置；磁盘空间需充足";
                        OpEllipsis(body, dDesc, innerX + 142f, ry + 1f, Math.Max(80f, innerW - 142f), 17f, 10.6f, FontStyle.Regular, Theme.Dim, StringAlignment.Near);
                        ry += 24f;
                        float dpx = 0f, dpy = 0f, dRowH = 34f;
                        Font dbf = Theme.F(11.6f, FontStyle.Bold);
                        for (int i = 0; i < _vmDriveChips.Count; i++)
                        {
                            ChipOption dc = _vmDriveChips[i];
                            if (dc == null) continue;
                            float tw = Theme.Measure(g, dc.Text, dbf).Width + 50f;
                            if (tw > innerW) tw = innerW;
                            if (tw < 110f) tw = 110f;
                            if (dpx > 0f && dpx + tw > innerW) { dpx = 0f; dpy += dRowH + chipGap; }
                            dc.Bounds = Theme.R(dpx, dpy, tw, dRowH);
                            dpx += tw + chipGap;
                        }
                        float dpH = _vmDriveChips.Count == 0 ? 0f : dpy + dRowH;
                        SetControlRect(_vmDrivePanel, innerX, ry, innerW, dpH);
                        ry += dpH + 10f;
                    }
                    else if (vmOk)
                    {
                        OpText(body, "页面文件位置（盘符）", innerX, ry, 13f, FontStyle.Regular, Theme.Text);
                        ry += 20f;
                        OpEllipsis(body, "未发现可作为页面文件位置的本地固定磁盘。", innerX, ry, innerW, 16f, 11.2f, FontStyle.Regular, Theme.Muted, StringAlignment.Near);
                        ry += 20f;
                    }
                    ry += 4f;
                    bool elevatedNow = Host.IsElevatedUi;
                    string hint;
                    Color hintColor;
                    if (_vmApplying) { hint = "正在应用虚拟内存设置，请稍候…"; hintColor = Theme.WarningSoft; }
                    else if (!string.IsNullOrEmpty(_vmResultText)) { hint = _vmResultText; hintColor = _vmResultOk ? Theme.SuccessText : Theme.WarningSoft; }
                    else if (_vmSelected == VmNoneTag) { hint = "当前配置未能匹配预设；请选择预设或“自定义”后再应用；也可以保持现状不修改。"; hintColor = Theme.Muted; }
                    else if (!elevatedNow) { hint = "需要管理员权限（请先开启管理员模式）；预设可以查看，应用按钮已禁用。"; hintColor = Theme.WarningSoft; }
                    else if (_vmSelected == VmCustomTag && !VmCustomReady()) { hint = "自定义大小无效：初始须不大于最大，且均为 1–64 GB。"; hintColor = Theme.WarningSoft; }
                    else if (_vmSelected != 0 && string.IsNullOrEmpty(_vmSelectedDrive)) { hint = "请先选择页面文件所在盘符后再应用。"; hintColor = Theme.WarningSoft; }
                    else if (_vmSelected == 0) { hint = "将切换为系统管理（推荐）：由 Windows 决定盘符与大小。修改需要管理员权限，通常重启后生效；本软件不会自动修改，只有你确认应用才会写入。"; hintColor = Theme.Muted; }
                    else { hint = "修改虚拟内存需要管理员权限，通常需重启后生效；移动盘符会移除其他盘上的页面文件设置；自定义允许初始与最大不同（1–64 GB）；磁盘空间需充足；本软件不会自动修改，只有你确认应用才会写入。"; hintColor = Theme.Muted; }
                    Font hf = Theme.F(10.8f, FontStyle.Regular);
                    List<string> hlines = Theme.Wrap(g, hint, hf, innerW);
                    int hcount = Math.Min(hlines.Count, 4);
                    for (int hi = 0; hi < hcount; hi++)
                    {
                        string htxt = hlines[hi];
                        float hy = ry + hi * 16f;
                        Color hcol = hintColor;
                        body.Add(delegate(Graphics gl) { Theme.DrawEllipsis(gl, htxt, hf, hcol, new RectangleF(innerX, hy, innerW, 15f), StringAlignment.Near); });
                    }
                    ry += hcount * 16f + 12f;
                    float h = ry - cardTop;
                    _vmCardTop = cardTop;
                    OpCard(_ops, x, cardTop, cw, h);
                    // Application action lives at the top-right of the card, aligned with the header, so it stays visible without scrolling down.
                    SetControlRect(_vmApplyBtn, x + cw - 18f - 176f, cardTop + 12f, 176f, 36f);
                    OpHeader(_ops, x, cardTop, cw, IconKind.Chip, Theme.Accent3, "虚拟内存", "可设置系统管理、预设 / 自定义大小与存放盘符", 188f);
                    _ops.AddRange(body);
                    cy = cardTop + h + 14f;
                }

                // ================= Card 1: 定时刷新 =================
                {
                    List<Action<Graphics>> body = new List<Action<Graphics>>();
                    float cardTop = cy;
                    float ry = cardTop + 56f;
                    ry = OpStepRow(body, ry, innerX, innerW, "办公模式间隔", "长期开机时的周期整理频率（1–180 分钟）", _officeInterval);
                    ry = OpStepRow(body, ry, innerX, innerW, "游戏模式间隔", "游戏运行期间的周期整理频率（1–180 分钟）", _gameInterval);
                    ry = OpStepRow(body, ry, innerX, innerW, "阈值触发最短间隔", "两次阈值触发整理之间的冷却时间（30–900 秒）", _cooldown);
                    ry += 8f;
                    OpText(body, "触发方式", innerX, ry, 13f, FontStyle.Regular, Theme.Text);
                    OpText(body, "选择自动整理的触发策略", innerX + 62f, ry + 2f, 10.8f, FontStyle.Regular, Theme.Dim);
                    ry += 26f;
                    SetControlRect(_modeSmart, innerX, ry, innerW, 54f);
                    ry += 54f + 8f;
                    SetControlRect(_modeInterval, innerX, ry, innerW, 54f);
                    ry += 54f + 10f;
                    ry = OpToggleRow(body, ry, innerX, innerW, "游戏启动时预清理", "游戏启动时先做一次深度整理（同一键轻松；需开启自动守护）", _preGameClean, Theme.Text);
                    float h = ry + 8f - cardTop;
                    OpCard(_ops, x, cardTop, cw, h);
                    OpHeader(_ops, x, cardTop, cw, IconKind.Clock, Theme.Sky, "定时刷新", "自动整理的周期、触发方式与游戏预清理");
                    _ops.AddRange(body);
                    cy = cardTop + h + 14f;
                }

                // ================= Card 2: 内存阈值 =================
                {
                    List<Action<Graphics>> body = new List<Action<Graphics>>();
                    float cardTop = cy;
                    float ry = cardTop + 56f;
                    ry = OpStepRow(body, ry, innerX, innerW, "办公模式占用阈值", "物理内存占用达到该比例时触发自动整理（50–95%）", _officeThreshold);
                    ry = OpStepRow(body, ry, innerX, innerW, "游戏模式占用阈值", "游戏模式下的占用阈值，通常可略高以避免打扰游戏（50–95%）", _gameThreshold);
                    ry = OpStepRow(body, ry, innerX, innerW, "临界占用阈值", "达到后自动执行深度整理（60–99%，须高于前两项）", _criticalThreshold);
                    ry = OpStepRow(body, ry, innerX, innerW, "最低可用内存", "可用内存低于该值时触发整理（300–8192 MB）", _minAvail);
                    ry = OpStepRow(body, ry, innerX, innerW, "临界最低可用内存", "可用内存低于该值时执行深度整理（200–4096 MB）", _criticalMinAvail);
                    ry += 8f;
                    ry = OpNote(body, g, ry, innerX, innerW, "临界占用阈值须高于办公 / 游戏阈值，临界最低可用内存不得高于最低可用内存。若数值冲突，保存时引擎会自动归一化（例如把临界值抬高到最高普通阈值 + 1），并以回读后的实际数值回显。");
                    float h = ry + 10f - cardTop;
                    OpCard(_ops, x, cardTop, cw, h);
                    OpHeader(_ops, x, cardTop, cw, IconKind.Gauge, Theme.Accent, "内存阈值", "达到占用阈值或可用内存下限即触发；临界时改用深度整理");
                    _ops.AddRange(body);
                    cy = cardTop + h + 14f;
                }

                // ================= Card 3: 游戏与保护 =================
                {
                    List<Action<Graphics>> body = new List<Action<Graphics>>();
                    float cardTop = cy;
                    float ry = cardTop + 56f;
                    ry = OpToggleRow(body, ry, innerX, innerW, "自动识别游戏", "监测到名单中的游戏进程时自动进入游戏模式并保护它", _autoDetectGames, Theme.Text);
                    ry = OpToggleRow(body, ry, innerX, innerW, "深度整理时也整理游戏进程", "可能造成游戏短暂卡顿；开启后深度整理也会整理游戏进程", _allowTrimGames, Theme.WarningSoft);
                    ry += 6f;
                    OpText(body, "游戏进程名单", innerX, ry, 13f, FontStyle.Regular, Theme.Text);
                    OpEllipsis(body, "不区分大小写；进程名不含 .exe，可用逗号或换行分隔；加入后即可被自动识别", innerX, ry + 19f, innerW, 16f, 11f, FontStyle.Regular, Theme.Muted, StringAlignment.Near);
                    ry += 40f;
                    SetControlRect(_gameProcesses, innerX, ry, innerW, 86f);
                    ry += 86f + 14f;
                    OpText(body, "永不整理的进程名单", innerX, ry, 13f, FontStyle.Regular, Theme.Text);
                    OpEllipsis(body, "写入这里或受保护列表中的进程永远不会被整理；同样以逗号或换行分隔", innerX, ry + 19f, innerW, 16f, 11f, FontStyle.Regular, Theme.Muted, StringAlignment.Near);
                    ry += 40f;
                    SetControlRect(_extraExcluded, innerX, ry, innerW, 86f);
                    ry += 86f + 14f;
                    OpText(body, "重点应用名单", innerX, ry, 13f, FontStyle.Regular, Theme.Text);
                    OpEllipsis(body, "运行期间每 10 分钟复查并深度维护（同一键轻松）；工作集 ≥50 MB 即纳入；逗号或换行分隔，不含 .exe", innerX, ry + 19f, innerW, 16f, 11f, FontStyle.Regular, Theme.Muted, StringAlignment.Near);
                    ry += 40f;
                    SetControlRect(_focusApps, innerX, ry, innerW, 86f);
                    ry += 86f + 12f;
                    OpText(body, "默认已含 WPS、AutoCAD 系列；内置黑夜君临 / Apex / 我的世界 专项守护（自动识别，无需配置）。", innerX, ry + 2f, 10.8f, FontStyle.Regular, Theme.Dim);
                    ry += 20f;
                    OpText(body, "提示：新游戏可把进程名加入上方名单（如 nightreign、r5apex）；名单修改后需保存生效。", innerX, ry + 2f, 10.8f, FontStyle.Regular, Theme.Dim);
                    ry += 20f;
                    float h = ry + 6f - cardTop;
                    OpCard(_ops, x, cardTop, cw, h);
                    OpHeader(_ops, x, cardTop, cw, IconKind.Gamepad, Theme.Accent, "游戏与保护", "自动识别游戏、保护名单与排除名单；修改后保存生效");
                    _ops.AddRange(body);
                    cy = cardTop + h + 14f;
                }

                // ================= Card 4: 其他 =================
                {
                    List<Action<Graphics>> body = new List<Action<Graphics>>();
                    float cardTop = cy;
                    float ry = cardTop + 56f;
                    ry = OpToggleRow(body, ry, innerX, innerW, "启动后直接最小化到托盘", "下次启动生效；后台守护照常运行", _startMinimized, Theme.Text);
                    ry = OpToggleRow(body, ry, innerX, innerW, "深度整理时裁剪系统文件缓存", "需要管理员权限；可能让系统短时间重新读盘，通常影响很小", _trimSystemCache, Theme.Text);

                    // Auto-start row (live install/uninstall + result message)
                    {
                        float rowY = ry;
                        string label = "开机自动启动";
                        string desc = "管理员：计划任务；受限模式：当前用户启动项；移动文件夹后需重新勾选";
                        string msg = _startupMessage;
                        bool ok = _startupOk;
                        Font mf = Theme.F(10.8f, FontStyle.Regular);
                        List<string> msgLines = null;
                        float msgH = 0f;
                        if (!string.IsNullOrEmpty(msg))
                        {
                            msgLines = Theme.Wrap(g, "↳ " + msg, mf, innerW - 66f);
                            msgH = msgLines.Count * 15.5f + 2f;
                        }
                        body.Add(delegate(Graphics gl)
                        {
                            Theme.Draw(gl, label, Theme.F(13f, FontStyle.Regular), Theme.Text, innerX, rowY + 5f);
                            Theme.DrawEllipsis(gl, desc, Theme.F(11f, FontStyle.Regular), Theme.Muted, new RectangleF(innerX, rowY + 24f, innerW - 64f, 16f), StringAlignment.Near);
                            if (msgLines != null)
                            {
                                Color mc = ok ? Theme.SuccessText : Theme.BannerText;
                                for (int i = 0; i < msgLines.Count; i++) Theme.Draw(gl, msgLines[i], mf, mc, innerX, rowY + 43f + i * 15.5f);
                            }
                        });
                        SetControlRect(_autoStart, innerX + innerW - 46f, rowY + 10f, 46f, 26f);
                        ry = rowY + 46f + msgH + 4f;
                    }

                    // Data directory row
                    {
                        float rowY = ry + 8f;
                        string dataDir = "";
                        try { dataDir = Host.Engine.DataDir; } catch (Exception) { }
                        if (string.IsNullOrEmpty(dataDir)) { try { dataDir = AppPaths.DataDir; } catch (Exception) { } }
                        body.Add(delegate(Graphics gl)
                        {
                            Theme.Draw(gl, "数据目录", Theme.F(13f, FontStyle.Regular), Theme.Text, innerX, rowY + 4f);
                            Theme.DrawEllipsis(gl, "配置、统计与日志保存在本机此目录，不会上传到网络", Theme.F(11f, FontStyle.Regular), Theme.Muted, new RectangleF(innerX, rowY + 23f, innerW - 150f, 16f), StringAlignment.Near);
                            RectangleF pr = new RectangleF(innerX, rowY + 46f, innerW, 32f);
                            Theme.FillRound(gl, pr, 9f, Theme.Input);
                            Theme.StrokeRound(gl, new RectangleF(pr.X + 0.5f, pr.Y + 0.5f, pr.Width - 1f, pr.Height - 1f), 9f, Theme.Border, 1f);
                            Theme.DrawEllipsis(gl, dataDir, Theme.Mono(11.4f, FontStyle.Regular), Theme.TextSoft, new RectangleF(pr.X + 12f, pr.Y, pr.Width - 24f, pr.Height), StringAlignment.Near);
                        });
                        SetControlRect(_btnOpenDir, innerX + innerW - 124f, rowY, 124f, 34f);
                        ry = rowY + 46f + 32f + 8f;
                    }
                    float h = ry + 12f - cardTop;
                    OpCard(_ops, x, cardTop, cw, h);
                    OpHeader(_ops, x, cardTop, cw, IconKind.Sliders, Theme.Sky, "其他", "启动行为、系统缓存、开机自启与数据位置");
                    _ops.AddRange(body);
                    cy = cardTop + h + 14f;
                }

                // ================= Card 5: 项目与更新（含「自动检测更新」开关） =================
                {
                    List<Action<Graphics>> body = new List<Action<Graphics>>();
                    float cardTop = cy;
                    float ry = cardTop + 56f;
                    OpText(body, "内存小憩（MemGuard）v" + UpdateChecker.CurrentVersion, innerX, ry, 13f, FontStyle.Bold, Theme.Text);
                    ry += 22f;
                    OpEllipsis(body, "项目地址：" + UpdateChecker.ProjectUrl, innerX, ry, innerW, 17f, 11.2f, FontStyle.Regular, Theme.TextSoft, StringAlignment.Near);
                    ry += 20f;
                    OpEllipsis(body, "开发：路人酒九 & 鲸宝 ｜ 启动时自动检测一次更新（下方「自动检测更新」开关可关闭）；发现新版自动下载安装包，点「立即安装」才升级。", innerX, ry, innerW, 17f, 10.8f, FontStyle.Regular, Theme.Muted, StringAlignment.Near);
                    ry += 24f;
                    string ustatus = string.IsNullOrEmpty(_updateStatus) ? "启动软件时会自动检测一次更新（可在下方「自动检测更新」开关关闭），也可点击「检测更新」按钮；发现新版后更新窗口会自动下载安装包，点「立即安装」才退出并升级。" : _updateStatus;
                    Color ucol = _updateError ? Theme.WarningSoft : (_updateHasNew ? Theme.SuccessText : Theme.TextSoft);
                    Font uf = Theme.F(11.2f, _updateHasNew ? FontStyle.Bold : FontStyle.Regular);
                    List<string> ulines = Theme.Wrap(g, ustatus, uf, innerW);
                    int ucount = Math.Min(ulines.Count, 6);
                    for (int ui = 0; ui < ucount; ui++)
                    {
                        string utxt = ulines[ui];
                        float uy = ry + ui * 16.5f;
                        body.Add(delegate(Graphics gl) { Theme.DrawEllipsis(gl, utxt, uf, ucol, new RectangleF(innerX, uy, innerW, 16f), StringAlignment.Near); });
                    }
                    ry += ucount * 16.5f + 12f;
                    float ubw = 128f, ubh = 34f, ugap = 8f;
                    float rowY = ry;
                    SetControlRect(_btnCheckUpdate, innerX, rowY, ubw, ubh);
                    SetControlRect(_btnProject, innerX + ubw + ugap, rowY, ubw, ubh);
                    // 「自动检测更新」直接放在「项目地址」按钮右侧，与更新操作同一行；修改立即保存。
                    float toggleW = 46f, toggleH = 26f;
                    float afterButtons = innerX + ubw + ugap + ubw;
                    float sepX = afterButtons + 11f;
                    Font nlFont = Theme.F(12f, FontStyle.Regular);
                    string autoLabel = "自动检测更新";
                    SizeF alSize = Theme.Measure(g, autoLabel, nlFont);
                    float labelX = sepX + 11f;
                    float toggleX = labelX + alSize.Width + 8f;
                    float toggleY = rowY + (ubh - toggleH) / 2f;
                    float labelY = toggleY + (toggleH - alSize.Height) / 2f;
                    SetControlRect(_autoUpdate, toggleX, toggleY, toggleW, toggleH);
                    body.Add(delegate(Graphics gl)
                    {
                        using (Pen sp = new Pen(Theme.Alpha(Theme.Border, 220), 1f)) gl.DrawLine(sp, sepX, rowY + 5f, sepX, rowY + ubh - 5f);
                        Theme.Draw(gl, autoLabel, nlFont, Theme.Text, labelX, labelY);
                    });
                    float hintY = rowY + ubh + 10f;
                    OpEllipsis(body, "开启后，启动软件时自动检测更新；关闭后仍可手动检测。", innerX, hintY, innerW, 17f, 10.6f, FontStyle.Regular, Theme.Muted, StringAlignment.Near);
                    ry = hintY + 18f;
                    float uh = ry + 8f - cardTop;
                    OpCard(_ops, x, cardTop, cw, uh);
                    OpHeader(_ops, x, cardTop, cw, IconKind.Refresh, Theme.Accent2, "项目与更新", "启动时自动检测一次更新（可关闭），也可手动检测；发现新版自动下载安装包");
                    _ops.AddRange(body);
                    cy = cardTop + uh + 14f;
                }
                // Footnote (honesty boundary)
                {
                    Font nf = Theme.F(10.8f, FontStyle.Regular);
                    string note = "说明：内存小憩只整理可回收的系统缓存、待机页与进程工作集，不会结束任何进程，也无法修复应用或游戏自身的真实内存泄漏；整理效果因机器状态而异。";
                    List<string> lines = Theme.Wrap(g, note, nf, cw - 16f);
                    float ny = cy + 2f;
                    _ops.Add(delegate(Graphics gl)
                    {
                        for (int i = 0; i < lines.Count; i++) Theme.Draw(gl, lines[i], nf, Theme.Dim, x + 8f, ny + i * 16f);
                    });
                    cy = ny + lines.Count * 16f + 12f;
                }
            }
            _contentH = cy + 14f;
            _cacheDirty = true;
        }

        /// <summary>Makes an in-scroll pill paint the exact settings content slice behind it (used by every card button: VM apply, data folder, project, update).</summary>
        private void AttachScrollBackdrop(PillButton button)
        {
            button.PaintBackdrop = delegate(Graphics g, Rectangle bounds) { PaintScrollButtonBackdrop(button, g, bounds); };
        }

        /// <summary>
        /// Paints the exact slice of the settings content cache behind a scroll-card pill button.
        /// The card surface, shadows and glass treatment are already part of the cache; copying the matching slice
        /// keeps the button background seamless in every theme instead of leaving a flat-colored square.
        /// </summary>
        private void PaintScrollButtonBackdrop(PillButton button, Graphics g, Rectangle bounds)
        {
            try
            {
                EnsureContentCache();
                if (_cacheBmp == null)
                {
                    g.Clear(Theme.Card);
                    return;
                }
                float s = Theme.S;
                int viewPxH = Math.Max(1, _scroll.Height);
                int offPx = (int)Math.Round(_scrollOffset * s);
                if (offPx < 0) offPx = 0;
                int maxOff = Math.Max(0, _cacheBmp.Height - viewPxH);
                if (offPx > maxOff) offPx = maxOff;
                int srcX = button.Left;
                int srcY = button.Top + offPx;
                int w = Math.Min(bounds.Width, _cacheBmp.Width - srcX);
                int h = Math.Min(bounds.Height, _cacheBmp.Height - srcY);
                g.Clear(Theme.Card);
                if (srcX < 0 || srcY < 0 || w <= 0 || h <= 0) return;
                Rectangle src = new Rectangle(srcX, srcY, w, h);
                GraphicsState st = g.Save();
                try
                {
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.CompositingQuality = CompositingQuality.HighSpeed;
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.SmoothingMode = SmoothingMode.None;
                    g.DrawImage(_cacheBmp, new Rectangle(0, 0, w, h), src, GraphicsUnit.Pixel);
                }
                finally { g.Restore(st); }
            }
            catch (Exception)
            {
                try { g.Clear(Theme.Card); } catch (Exception) { }
            }
        }

        private void OnScrollPaint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Prepare(g);
            float s = Theme.S;
            float w = _scroll.Width / s;
            float h = _scroll.Height / s;
            if (w <= 2f || h <= 2f) return;
            EnsureContentCache();
            try
            {
                int viewPxW = Math.Max(1, _scroll.Width);
                int viewPxH = Math.Max(1, _scroll.Height);
                if (_cacheBmp != null)
                {
                    int offPx = (int)Math.Round(_scrollOffset * s);
                    if (offPx < 0) offPx = 0;
                    int maxOff = Math.Max(0, _cacheBmp.Height - viewPxH);
                    if (offPx > maxOff) offPx = maxOff;
                    int srcW = Math.Min(viewPxW, _cacheBmp.Width);
                    int srcH = Math.Min(viewPxH, _cacheBmp.Height);
                    // High-quality compositing would force a slow per-pixel blend for a 1:1 copy; use a raw copy blit here
                    // and restore the high-quality state for the scrollbar right after.
                    GraphicsState gst = g.Save();
                    try
                    {
                        g.CompositingMode = CompositingMode.SourceCopy;
                        g.CompositingQuality = CompositingQuality.HighSpeed;
                        g.InterpolationMode = InterpolationMode.NearestNeighbor;
                        g.PixelOffsetMode = PixelOffsetMode.Half;
                        g.SmoothingMode = SmoothingMode.None;
                        g.DrawImage(_cacheBmp, new Rectangle(0, 0, srcW, srcH), new Rectangle(0, offPx, srcW, srcH), GraphicsUnit.Pixel);
                    }
                    finally { g.Restore(gst); }
                }
                else
                {
                    g.Clear(Theme.Bg);
                }
            }
            catch (Exception) { }
            // Scrollbar is painted directly in device pixels (logical metrics are still stored for hit-testing).
            g.ResetTransform();
            g.ScaleTransform(s, s);
            float max = MaxScroll();
            if (max > 0.01f)
            {
                float tx = w - 11f;
                float tt = 4f;
                float th = Math.Max(20f, h - 8f);
                float thumbH = Math.Max(32f, th * Math.Min(1f, h / _contentH));
                float ratio = _scrollOffset / max;
                if (ratio < 0f) ratio = 0f; if (ratio > 1f) ratio = 1f;
                _sbTrackTop = tt; _sbTrackH = th;
                _sbThumbH = thumbH;
                _sbThumbY = tt + (th - thumbH) * ratio;
                Theme.FillRound(g, new RectangleF(tx, tt, 6f, th), 3f, Theme.Track);
                Theme.FillRound(g, new RectangleF(tx, _sbThumbY, 6f, thumbH), 3f, _dragThumb ? Theme.Accent : Theme.Mix(Theme.TrackOff, Theme.Accent, 0.45f));
            }
        }

        /// <summary>Renders the whole static scroll content into one cached 32bpp bitmap (flat gradient + cards/text; no drifting blobs). Rebuilt only on resize/theme/content change.</summary>
        private void EnsureContentCache()
        {
            if (_scroll.Width <= 0 || _scroll.Height <= 0 || _contentH <= 0f) return;
            int wPx = Math.Max(1, _scroll.Width);
            int hPx = Math.Max(_scroll.Height, (int)Math.Ceiling(_contentH * Theme.S));
            bool geomOk = _cacheBmp != null && _cacheThemeId == Theme.ThemeId && _cacheBmp.Width == wPx && _cacheBmp.Height == hPx;
            if (geomOk && !_cacheDirty) return;
            if (geomOk && _cacheDirty && DateTime.UtcNow.Ticks < _scrollActiveUntilTicks)
            {
                // A data/VM refresh dirtied the cache mid-scroll: keep blitting the previous bitmap and rebuild once scrolling settles.
                _cacheDeferred = true;
                ScheduleApplyPositions();
                return;
            }
            Bitmap bmp = null;
            try
            {
                bmp = new Bitmap(wPx, hPx, PixelFormat.Format32bppPArgb);
                using (Graphics bg = Graphics.FromImage(bmp))
                {
                    Theme.Prepare(bg);
                    bg.CompositingQuality = CompositingQuality.HighSpeed; // HighQuality compositing makes the one-off cache render ~10x slower (291ms -> ~25ms)
                    bg.ScaleTransform(Theme.S, Theme.S);
                    float wl = wPx / Theme.S, hl = hPx / Theme.S;
                    using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(0f, 0f, Math.Max(2f, wl), Math.Max(2f, hl)), Theme.Bg, Theme.Mix(Theme.Bg, Theme.Accent2, 0.07f), 90f))
                    {
                        bg.FillRectangle(lb, 0f, 0f, wl, hl);
                    }
                    for (int i = 0; i < _ops.Count; i++)
                    {
                        try { _ops[i](bg); } catch (Exception) { }
                    }
                }
            }
            catch (Exception)
            {
                if (bmp != null) { try { bmp.Dispose(); } catch (Exception) { } }
                bmp = null;
            }
            if (bmp == null) { _cacheDirty = true; return; }
            Bitmap old = _cacheBmp;
            _cacheBmp = bmp;
            _cacheThemeId = Theme.ThemeId;
            _cacheDirty = false;
            _cacheDeferred = false;
            if (old != null) { try { old.Dispose(); } catch (Exception) { } }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Prepare(g);
            g.Clear(Theme.Bg);
            g.ScaleTransform(Theme.S, Theme.S);
            float pw = ClientSize.Width / Theme.S, ph = ClientSize.Height / Theme.S;
            if (pw <= 4f || ph <= 4f) return;
            PaintPageBackground(g, pw, ph);
            g.TranslateTransform(0f, EnterOffset);
            if (_cw <= 0f) { ComputePageLayout(); if (_cw <= 0f) return; }
            DrawTitle(g, _x0, 14f, "设置", "调整守护策略、阈值与保护名单；保存后立即生效", _cw - 8f);
            if (_banner) DrawBanner(g, new RectangleF(_x0, _bannerTop, _cw, 30f), BannerText);

            // Fixed footer bar
            RectangleF fr = new RectangleF(_x0, _footerY, _cw, 54f);
            Theme.FillRound(g, fr, 14f, Theme.Surface);
            Theme.StrokeRound(g, new RectangleF(fr.X + 0.5f, fr.Y + 0.5f, fr.Width - 1f, fr.Height - 1f), 14f, Theme.BorderHi, 1f);
            Color fc; IconKind fi; Color fg;
            switch (_feedbackKind)
            {
                case FeedbackKind.Saved: fc = Theme.SuccessText; fi = IconKind.Check; fg = Theme.SuccessText; break;
                case FeedbackKind.Dirty: fc = Theme.Warning; fi = IconKind.Info; fg = Theme.WarningSoft; break;
                case FeedbackKind.Defaults: fc = Theme.Warning; fi = IconKind.Info; fg = Theme.WarningSoft; break;
                case FeedbackKind.Error: fc = Theme.DangerText; fi = IconKind.Warning; fg = Theme.DangerText; break;
                default: fc = Theme.Dim; fi = IconKind.Info; fg = Theme.Muted; break;
            }
            float fcx = fr.X + 24f;
            float fcy = fr.Y + fr.Height / 2f;
            Theme.Circle(g, fcx, fcy, 10f, Theme.Alpha(fc, 32));
            IconArtist.Draw(g, fi, new RectangleF(fcx - 6f, fcy - 6f, 12f, 12f), fc, 1.8f);
            Theme.DrawEllipsis(g, _feedbackText, Theme.F(12f, FontStyle.Regular), fg, new RectangleF(fcx + 18f, fr.Y, Math.Max(40f, _footerTextW), fr.Height), StringAlignment.Near);
            PaintPageOverlay(g, pw, ph);
        }
    }
}
