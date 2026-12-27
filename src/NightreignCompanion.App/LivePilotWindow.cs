using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using NightreignCompanion.Capture;
using NightreignCompanion.Core;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed partial class LivePilotWindow : Window
{
    private readonly WindowCaptureSource _capture = new();
    private Preparation _preparation;
    private readonly HubReturnGate _home = new();
    private readonly WindowsOcrRecognizer _ocr = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly LiveOverlay _overlay = new();
    private readonly MapPatchTracker _tracker = new();
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly Border _preview = new() { Background = Palette.Input, ClipToBounds = true };
    private readonly ComboBox _windows = new() { DisplayMemberPath = "Title", MinWidth = 240 };
    private readonly ComboBox _languages = new() { MinWidth = 110 };
    private readonly ComboBox _characters = new();
    private readonly ComboBox _preferredFamily = new() { DisplayMemberPath = "Name" };
    private readonly ComboBox _regionKind = new();
    private readonly ComboBox _anchorNode = new() { DisplayMemberPath = "Name" };
    private readonly ComboBox _inventoryLayout = new();
    private readonly TextBox _mapWords = new(), _lootWords = new(), _inventoryWords = new(), _correction = new();
    private readonly ComboBox _catalogChoice = new() { DisplayMemberPath = "Display", IsEditable = true, IsTextSearchEnabled = true };
    private readonly TextBlock _state = Text("未连接游戏", 16), _status = Text("先启动游戏，刷新后选择游戏窗口。", 13), _catalogState = Text("", 12), _routeState = Text("尚未标定本局地图", 13);
    private readonly StackPanel _advice = new(), _inventory = new(), _marksPanel = new();
    private readonly TextBox _ocrText = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MinHeight = 100, MaxHeight = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private LiveSettings _settings;
    private ItemCatalog _catalog = ItemCatalog.Empty;
    private readonly Dictionary<string, string[]> _guidanceSources = new(StringComparer.Ordinal);
    private VisionCoordinator _vision;
    private PixelFrame? _frame;
    private OcrDocument? _document;
    private VisionUpdate _update = new();
    private MapCalibration? _calibration;
    private HeaderTemplate? _header;
    private readonly List<LiveMark> _marks = [];
    private readonly List<MapAnchor> _anchorInputs = [];
    private readonly Dictionary<string, (string Name, int Count)> _slotStability = new();
    private readonly HashSet<string> _confirmedLoot = new(StringComparer.Ordinal);
    private readonly List<LiveOwned> _owned = [];
    private SessionDocument? _routeSession;
    private RoutePlan? _routePlan;
    private bool _sceneChanging;
    private MapIconGuide.Direction? _pendingMap;
    private bool _busy, _connected, _closed, _marking, _drawingRegion, _paused;
    private NormalizedPoint? _dragStart;
    private long _runId, _profileRevision = 1, _geometryRevision = 1, _lastFrame;
    private readonly CancellationTokenSource _shutdown = new();
    private string _mapId = "live-map-" + Guid.NewGuid().ToString("N");
    private DateTimeOffset _lastGoodObservation;
    private CaptureIdentity? _boundTarget;
    private long _visionEpoch;
    private bool _runEndObserved;
    private nint _windowHandle;

    internal LivePilotWindow(bool playMode=false, CoachPreferences? coachPreferences = null)
    {
        _coach = new(coachPreferences ?? CoachPreferences.Local());
        Title = "黑夜君临 · 征战助手"; Width = 1420; Height = 940; MinWidth = 1050; MinHeight = 700;
        Background = Palette.Background; Foreground = Palette.Text; FontFamily = new("Microsoft YaHei UI"); WindowStartupLocation = WindowStartupLocation.CenterScreen;
        _settings = LiveSettings.Load();
        if (LiveSettings.LoadWarning is { } warning) _status.Text = warning;
        LoadCatalog(); LoadGuidanceSources();
        _vision = new(CurrentProfile(), _catalog);
        _advanced = Build();
        if(playMode) InitializePlaySurface();
        else Content = _advanced;
        _timer.Tick += async (_, _) => await TickAsync();
        _overlayFollow.Tick += (_, _) => FollowGameOverlay();
        _preview.MouseRightButtonDown+=(_,e)=>
        {
            if (_marking || _drawingRegion || PointAt(e.GetPosition(_preview)) is not {} point) return;
            PickEndpoint(point);e.Handled=true;
        };
        _preview.MouseLeftButtonDown += PreviewDown;
        _preview.MouseLeftButtonUp += PreviewUp;
        SourceInitialized += (_, _) => _ = NativeWindow.SetWindowDisplayAffinity(new WindowInteropHelper(this).Handle, 0x11);
        _openingRelics.Changed += RecheckOpening;
        Closed += (_, _) => { OpeningRelicStore.Shared.Changed -= RecheckOpening; CloseAll(); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { CancelEditing(); e.Handled = true; } };
        RefreshWindows();
        try
        {
            _languages.ItemsSource = _ocr.InstalledLanguages;
            _languages.SelectedItem = _settings.Language is not null && _ocr.InstalledLanguages.Contains(_settings.Language) ? _settings.Language
                : _ocr.InstalledLanguages.FirstOrDefault(tag => tag.StartsWith("zh", StringComparison.OrdinalIgnoreCase)) ?? _ocr.InstalledLanguages.FirstOrDefault();
            if (!_ocr.InstalledLanguages.Any(tag => tag.StartsWith("zh", StringComparison.OrdinalIgnoreCase))) _status.Text = "系统未提供中文 OCR。中文游戏请先在 Windows 语言设置中补齐中文文字识别，再重开程序；英文 OCR 不能替代中文。";
        }
        catch (Exception ex) { _status.Text = "无法读取 Windows OCR 语言。" + ex.Message; }
        _timer.Start();
    }

    private UIElement Build()
    {
        var root = new Grid { Margin = new Thickness(22) };
        root.RowDefinitions.Add(new() { Height = GridLength.Auto }); root.RowDefinitions.Add(new()); root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var header = new StackPanel();
        header.Children.Add(Text("连接游戏", 26, FontWeights.SemiBold));
        var connect = new WrapPanel { Margin = new(0, 14, 0, 10) };
        connect.Children.Add(_windows); connect.Children.Add(Button("刷新窗口", RefreshWindows)); connect.Children.Add(Button("连接", async () => await ConnectAsync()));
        connect.Children.Add(Button("断开", Disconnect)); connect.Children.Add(_languages);
        connect.Children.Add(Button("进入游戏叠加", async () => await EnterGameOverlayAsync(Owner is OfflineWorkspaceWindow { CanRecoverOverlaySettings: true } || _desktopShell is { HasTray: true } || _desktopShell is { EditRegistered: true })));
        connect.Children.Add(Button("保存诊断画面", SaveDiagnostic));
        header.Children.Add(connect); header.Children.Add(_state); header.Children.Add(_catalogState); root.Children.Add(header);
        var columns = new Grid { Margin = new(0, 16, 0, 10) };
        columns.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) }); columns.ColumnDefinitions.Add(new() { Width = new GridLength(355) });
        var center = new Grid { Margin = new(0, 0, 18, 0) };
        center.RowDefinitions.Add(new() { MinHeight = 200 }); center.RowDefinitions.Add(new() { Height = GridLength.Auto });
        _preview.Child = _image; center.Children.Add(_preview);
        var tools = new StackPanel { Margin = new(0, 12, 0, 0) };
        var mapActions = new WrapPanel();
        mapActions.Children.Add(Button("恢复自动终点",()=>PickEndpoint(null)));
        mapActions.Children.Add(Button("手标路线", () => BeginMarks()));
        mapActions.Children.Add(Button("完成标定", Calibrate));
        mapActions.Children.Add(Button("撤销地标", UndoLastMark)); mapActions.Children.Add(Button("取消编辑", CancelEditing));
        mapActions.Children.Add(Button("清空标记", ClearMarks));
        mapActions.Children.Add(Button("导入真实路线", ImportRoute));
        mapActions.Children.Add(Button("暂停/继续预览", () => { _paused = !_paused; _overlay.Hide(); _status.Text = _paused ? "预览已冻结，可框选区域或标记。连接恢复后会重新检查地图。" : "预览继续。"; }));
        tools.Children.Add(mapActions); tools.Children.Add(_anchorNode); tools.Children.Add(_routeState); tools.Children.Add(_marksPanel);
        _anchorNode.Visibility = Visibility.Collapsed;
        var setup = new StackPanel();
        setup.Children.Add(Text("默认识别条件尚待游戏实测。识别不准时先框选标题或名称，再调整关键词。", 13));
        _regionKind.ItemsSource = new[] { "地图标题", "掉落识别区", "背包识别区", "掉落武器名称", "背包武器名称", "掉落词条详情", "背包词条详情", "背包六格名称列表" }; _regionKind.SelectedIndex = 0;
        setup.Children.Add(_regionKind); setup.Children.Add(Button("框选区域", () => { if (_frame is null) { _status.Text = "请先连接画面。"; return; } _labelPending=null; BeginEditCheckpoint(); _paused = true; _drawingRegion = true; _marking = false; _overlay.Hide(); _status.Text = "在预览上拖出一个矩形；地图标题会同时学习本次标题图像。Esc 取消。"; }));
        setup.Children.Add(Text("六格列表布局", 12)); _inventoryLayout.ItemsSource = new[] { "六行", "两列三行", "三列两行" }; _inventoryLayout.SelectedIndex = Math.Clamp(_settings.InventoryColumns - 1, 0, 2); setup.Children.Add(_inventoryLayout);
        setup.Children.Add(SymbolControls());
        setup.Children.Add(Text("地图关键词，多个词用 | 分开", 12)); _mapWords.Text = _settings.MapKeywords; setup.Children.Add(_mapWords);
        setup.Children.Add(Text("掉落关键词", 12)); _lootWords.Text = _settings.LootKeywords; setup.Children.Add(_lootWords);
        setup.Children.Add(Text("背包关键词", 12)); _inventoryWords.Text = _settings.InventoryKeywords; setup.Children.Add(_inventoryWords);
        setup.Children.Add(Button("应用并保存识别设置", ApplySettings));
        setup.Children.Add(new Expander { Header = "当前 OCR 文字", Content = _ocrText, Foreground = Palette.Text });
        tools.Children.Add(new Expander { Header = "识别设置", Content = new ScrollViewer { Content = setup, MaxHeight = 270, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }, Foreground = Palette.Muted });
        tools.Children.Add(new Expander { Header = "游戏内叠加外观", Content = BuildOverlaySettings(), Foreground = Palette.Muted });
        Grid.SetRow(tools, 1); center.Children.Add(tools); columns.Children.Add(center);
        var side = new StackPanel();
        side.Children.Add(Text("角色", 15)); _characters.ItemsSource = new[] { "追踪者", "守护者", "铁眼", "女爵", "无赖", "复仇者", "隐士", "执行者", "学者", "送葬者" }; _characters.SelectedItem = _settings.Character;
        _characters.SelectionChanged += (_, _) => { if (!_editingBuild && _characters.SelectedItem is string character) { if (character != "铁眼") _coach.Enable(false); _autoRole.IsChecked=false; _settings = _settings with { Character = character, Checklist = null, Opening = null, AutoRole=false, PreferredBuild="", BuildLocked=false }; SaveChoices(); _overlay.Hide(); RenderAdvice(); } }; side.Children.Add(_characters);
        side.Children.Add(BuildExpedition());
        side.Children.Add(Text("武器偏好", 13));
        var families = new[] { new FamilyChoice("", "跟随角色推荐"), new("greatsword", "大剑"), new("colossal_sword", "特大剑"), new("bow", "弓"), new("katana", "刀"), new("staff", "法杖"), new("seal", "圣印记"), new("shield", "盾"), new("dagger","短剑"), new("halberd","戟"), new("colossal_weapon","特大武器"), new("hammer","锤"), new("thrusting_sword","刺剑"), new("greatbow","大弓"), new("great_spear","大矛"), new("spear","矛"), new("heavy_thrusting_sword","重刺剑"), new("greataxe","大斧"), new("straight_sword","直剑"), new("curved_sword","曲剑"), new("great_hammer","大槌"), new("fist","拳头") };
        _preferredFamily.ItemsSource = families; _preferredFamily.SelectedItem = families.FirstOrDefault(family => family.Id == _settings.PreferredFamily) ?? families[0];
        _preferredFamily.SelectionChanged += (_, _) => { if (!_editingBuild && _preferredFamily.SelectedItem is FamilyChoice family) { _settings = _settings with { PreferredFamily = family.Id, PreferredBuild = "", Checklist = null, BuildLocked = false }; SaveChoices(); _overlay.Hide(); RenderAdvice(); } }; side.Children.Add(_preferredFamily);
        side.Children.Add(Text("掉落武器与当前详情", 20, FontWeights.SemiBold)); side.Children.Add(_advice);
        side.Children.Add(Text("路线大方向", 12));
        var focusChoices = new[] { new Choice("auto", "按状态和当前目标"), new("supply", "先补药瓶"),
            new("strengthen", "优先强化武器"), new("fire", "寻找火属性对策装备") };
        var routeFocus = new ComboBox { ItemsSource = focusChoices, DisplayMemberPath = "Display",
            SelectedItem = focusChoices.FirstOrDefault(choice => choice.Id == _settings.RouteFocus) ?? focusChoices[0] };
        routeFocus.SelectionChanged += (_, _) =>
        {
            if (routeFocus.SelectedItem is Choice focus) { _settings = _settings with { RouteFocus = focus.Id }; SaveChoices(); }
        };
        side.Children.Add(routeFocus);
        var candidateContext = new ComboBox { ItemsSource = new[] { "来源待确认", "地面拾取", "商店", "球体" }, SelectedIndex = _settings.CandidateContext switch { "ground" => 1, "shop" => 2, "orb" => 3, _ => 0 } };
        candidateContext.SelectionChanged += (_, _) => { _settings = _settings with { CandidateContext = candidateContext.SelectedIndex switch { 1 => "ground", 2 => "shop", 3 => "orb", _ => "unknown" } }; SaveChoices(); _overlay.Hide(); RenderAdvice(); };
        side.Children.Add(Text("本次检视来源（由玩家确认）", 12)); side.Children.Add(candidateContext);
        side.Children.Add(Button("流派与遗物", OpenBuildDesk));
        side.Children.Add(BuildOrbReview());
        side.Children.Add(BuildChoiceChecks());
        side.Children.Add(Text("常用出手",12));
        var combatStyle=new ComboBox {ItemsSource=new[]{"稳健","大剑","跳跃攻击","翻滚攻击","防御反击","施法"},SelectedItem=_settings.CombatStyle};
        combatStyle.SelectionChanged+=(_,_)=> { if(combatStyle.SelectedItem is string style) { _settings=_settings with {CombatStyle=style}; SaveChoices(); ShowOrbChoice(); RenderAdvice(); RenderInventory(); } }; side.Children.Add(combatStyle);
        side.Children.Add(BuildJourneyProgress());
        side.Children.Add(Button("打开地图推演",()=>new ExpeditionLabWindow {Owner=this}.ShowDialog()));
        side.Children.Add(Button("闪避节奏练习",()=>new FramePracticeWindow {Owner=this}.ShowDialog()));
        var correction = new StackPanel(); correction.Children.Add(Text("名称未识别时，选择实际对应物品并确认一次。", 12)); correction.Children.Add(_correction); correction.Children.Add(_catalogChoice); correction.Children.Add(Button("确认名称对应", ConfirmAlias));
        side.Children.Add(new Expander { Header = "修正识别名称", Content = correction, Foreground = Palette.Muted });
        side.Children.Add(Text("已看见的背包武器", 20, FontWeights.SemiBold)); side.Children.Add(Text("逐件查看装备详情，或框选背包名称列表自动读取。未展示的格子和词条仍然未知；换装后需要刷新。", 12)); side.Children.Add(_inventory);
        side.Children.Add(Button("手动规划工作台", () => new MainWindow(false) { Owner = this }.Show()));
        var scroll = new ScrollViewer { Content = side, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Grid.SetColumn(scroll, 1); columns.Children.Add(scroll); Grid.SetRow(columns, 1); root.Children.Add(columns);
        _status.Foreground = Palette.Gold; Grid.SetRow(_status, 2); root.Children.Add(_status);
        RefreshCatalogChoices(); return root;
    }

    private void RefreshWindows()
    {
        var old = (_windows.SelectedItem as CaptureWindow)?.Hwnd;
        var available = WindowCatalog.Enumerate().Where(window => window.ProcessId != Environment.ProcessId).ToArray();
        _windows.ItemsSource = available;
        _windows.SelectedItem = available.FirstOrDefault(window => window.Hwnd == old) ?? available.FirstOrDefault(IsAutoGameWindow);
    }
    private async Task ConnectAsync()
    {
        if (_windows.SelectedItem is not CaptureWindow window) { _status.Text = "先选择一个游戏窗口。"; return; }
        if (_languages.SelectedItem is not string language) { _status.Text = "没有可用的本地 OCR 语言。"; return; }
        Disconnect();
        try
        {
            await _capture.StartAsync(window.Hwnd);
            _connected = true; _windowHandle = window.Hwnd; _runId++; _lastFrame = 0; _paused = false;
            _settings = _settings with { Language = language }; _settings.Save();
            _state.Text = "已连接 · 等待画面"; _status.Text = "打开地图或装备界面。识别区可在预览中调整；画面默认不会保存。";
        }
        catch (Exception ex) { Disconnect(); _status.Text = "连接失败。" + ex.Message; }
    }
    private void Disconnect()
    {
        StopGameOverlay();
        _labelPending=null; _editCheckpoint = null; _marking = false; _drawingRegion = false; _paused = false; _dragStart = null; _preview.ReleaseMouseCapture();
        if (_connected || _boundTarget is not null) ResetExpedition();
        _connected = false; _windowHandle = 0; _boundTarget = null; _header = null; _runEndObserved = false; _runId++; _capture.Stop(); _ocr.Reset(); _overlay.Hide(); _frame = null; _document = null;
        LeaveRite(); ResetOrb(); _passives.Clear(); _quote=null; _discard.Items.Clear(); _owned.Clear(); _slotStability.Clear(); _confirmedLoot.Clear(); _update = new(); _image.Source = null; _lastGoodObservation = default;
        InvalidateMap(); RebuildVision(); RenderInventory(); RenderAdvice(); _state.Text = "未连接游戏";
    }
    private async Task TickAsync()
    {
        if (_closed || !_connected) return;
        // The freshness watchdog runs even while OCR is busy or the editor preview is paused.
        if (_lastGoodObservation != default && DateTimeOffset.UtcNow - _lastGoodObservation > TimeSpan.FromSeconds(2.5))
        {
            // Invalidate displayed advice without resetting the same source's
            // confirmation state while a newer frame is being processed.
            _lastGoodObservation = default;
            _mapDirection=null;_fieldJourney=null;
            _lastMapDirection = _lastMapDirection?.PauseArrival(lost: true);
            LeaveRite(); _preparation = Preparation.None; _update = new(); RefreshExpedition();
            _overlay.Hide(); RenderAdvice();
        }
        RefreshCoachClock();
        if (_busy || _paused) return;
        if (!_capture.TryGetLatestFrame(out var frame) || frame is null)
        { ClearLiveAdvice("等待窗口画面"); if (_capture.LastFault is not null) _status.Text = _capture.LastFault; return; }
        if (DateTimeOffset.UtcNow - frame.CapturedAt > TimeSpan.FromSeconds(2.5)) { ClearLiveAdvice("画面已过期"); return; }
        BindFrameTarget(frame.Target);
        if (frame.Revision <= _lastFrame) { if (!_gameOverlayMode && _vision.GetCurrent(DateTimeOffset.UtcNow).SuppressOverlay) _overlay.Hide(); return; }
        _busy = true; var runId = _runId; var profile = _profileRevision; var journeyRevision = _journeyRevision;
        try
        {
            _lastFrame = frame.Revision;
            var sceneProfile = CurrentProfile();
            // Registration uses only this immutable frame. Start it alongside
            // the HUD pass when the paired layer controls agree on the scene.
            var previousDirection = _lastMapDirection ?? _pendingMap;
            var paired=VisionCoordinator.MapControlsVisible(frame,sceneProfile);
            var auto=(_gameOverlayMode || _board is not null) && _calibration is null && _marks.Count==0;
            if (paired!=_update.MapIsOpen && sceneProfile.MapControls.Length==2 &&
                (paired || _frame is {} prior && VisionCoordinator.MapControlsVisible(prior,sceneProfile)))
            {
                _sceneChanging=true;
                _overlay.Hide();
            }
            var icons=_mapIcons;
            Task<MapIconGuide.Direction?> Observe()=>Task.Run(()=>icons.Observe(frame,previousDirection),_shutdown.Token);
            var scan=paired && auto ? Observe():null;
            var read=LiveOcrPipeline.ReadAsync(_ocr, frame, sceneProfile, _catalog, _languages.SelectedItem as string, _shutdown.Token, _relicReader, _update.RawScene == VisionScene.Relics);
            if(scan!=null) await Task.WhenAll(read,scan);
            var document=await read;
            if (_closed || !_connected || _paused || runId != _runId || profile != _profileRevision || journeyRevision != _journeyRevision) return;
            var calibrated = _calibration;
            var landmarks = _tracker.ReferenceLandmarks;
            var map = VisionCoordinator.Classify(frame, document.Lines, sceneProfile) == VisionScene.Map;
            var hasHud = ExpeditionHud.Visible(frame);
            var readings = map || hasHud ? _readings.Observe(frame, document,
                map ? _mapIcons.Symbols.IdentifyBoss(frame) : "") : _readings;
            var alignment = map && calibrated?.Target == frame.Target && landmarks is not null
                ? await Task.Run(() => landmarks.Register(MapViewLandmarks.Read(frame)), _shutdown.Token) : null;
            var observation=auto && map ? await (scan ?? Observe()) : null;
            if (_closed || !_connected || _paused || runId != _runId || profile != _profileRevision || journeyRevision != _journeyRevision) return;
            if (!_capture.IsRunning || _capture.CurrentTarget != frame.Target)
            { InvalidateMap(); ClearLiveAdvice("等待当前窗口的新识别结果。"); return; }
            if (DateTimeOffset.UtcNow - frame.CapturedAt > TimeSpan.FromSeconds(2.5))
            { ClearLiveAdvice("本帧已过期，等待同一窗口的新画面。"); return; }
            _frame = frame;
            if (IsVisible && Content!=_board) _image.Source = Bitmap(frame);
            _document = document with { ProfileRevision = profile };
            var slot = map || _settings.InventoryListRegion != null ? null : InventoryCursor.Locate(frame);
            _update = _vision.Process(frame, _document, DateTimeOffset.UtcNow, slot);
            _preparation = _update.Accepted ? PreparationReader.Read(frame, _document, _update.RawScene, _update.StableScene) : Preparation.None;
            if (_update.Accepted) _party.Observe(frame, _document, _preparation);
            _capture.SetIdle(_preparation is Preparation.Roundtable or Preparation.Title or Preparation.SystemNotice);
            _mapAlignment = calibrated is not null && ReferenceEquals(calibrated, _calibration) ? alignment : null;
            if (_update.Accepted && (map || hasHud) && _update.RawScene is not (VisionScene.Results or VisionScene.Relics)) AcceptReadings(readings);
            if (sceneProfile.InventoryItemNameRegion is { } caption) _carried.Observe(frame, _update, _document, caption);
            if (_party.GaolAgreed && !RunSettings().Kit.Contains(StoneswordKey.Name)) _party.GaolAgreed = false;
            var needs = JourneyState(frame, document, readings);
            _sceneChanging=false;
            // Reuse landmarks across the two required frames. The first frame
            // alone cannot advance progress, populate the field card or draw.
            _pendingMap=_update.Accepted && map && !_update.MapIsOpen && _lastMapDirection is null ? observation : null;
            _mapDirection = _update.MapIsOpen && _update.RawScene == VisionScene.Map ? observation?.Plan(needs,frame.CapturedAt) : null;
            _lastMapDirection = _mapDirection ?? _lastMapDirection?.PauseArrival(lost: map && observation == null);
            _fieldJourney = !_update.MapIsOpen && _lastMapDirection is { } last && last.CanGuideAt(frame.CapturedAt)
                ? last.Journey.Advance(last.ReferencePlayer, needs, frame.CapturedAt, observeArrival: false) : null;
            ObserveRunBoundary(); ObserveOrb(); ObserveRelics();
            _lastGoodObservation = _update.Accepted ? frame.CapturedAt : _lastGoodObservation;
            _ocrText.Text = string.Join(Environment.NewLine, document.Lines.Select(line => line.Text));
            var scene = _preparation switch
            {
                Preparation.Title => "游戏标题",
                Preparation.SystemNotice => "游戏系统提示",
                Preparation.Roundtable => "圆桌厅堂",
                Preparation.Facilities => "圆桌菜单",
                Preparation.Departure => "出击设置",
                Preparation.Quiet => "等待场景",
                _ => SceneName(_update.StableScene)
            };
            _state.Text = "已连接 · " + scene + $" · {frame.Width}×{frame.Height}";
            if (_update.Accepted && _update.StableScene == VisionScene.Inventory && _update.RawScene == VisionScene.Inventory) ObserveInventoryList(frame, document);
            else _slotStability.Clear();
            if (ObserveInventoryDetail(frame, _update)) RenderInventory();
            RefreshExpedition(); RenderAdvice(); UpdateOverlay(frame);
        }
        catch (OperationCanceledException) { ClearLiveAdvice("识别已取消，等待当前画面。"); }
        catch (Exception ex) { ClearLiveAdvice("识别暂停"); _status.Text = ex.Message; }
        finally { _busy = false; }
    }
    private void ObserveRunBoundary()
    {
        if (_frame is not { } frame || frame.Target != _boundTarget || _update.FrameRevision != frame.Revision) return;
        var results = _update is { Accepted: true, RawScene: VisionScene.Results, StableScene: VisionScene.Results };
        var home = _home.Observe(frame, _update, _preparation, _mapDirection is { PlayerVisible: true });
        if (results || home)
        {
            if (_runEndObserved) return;
            _runEndObserved = true;
            _workspaceExpired = true;
            ResetExpedition(completed: true);
            ResetOrb();
            _passives.Clear();
            _quote = null;
            _discard.Items.Clear();
            _owned.Clear();
            _slotStability.Clear();
            _confirmedLoot.Clear();
            ClearMarks();
            if (home) _preparation = Preparation.Roundtable;
            RenderInventory();
            _status.Text = home ? "已回到圆桌，已清空上一局的路线和装备。可选择新的出击计划。" :
                "本局已结束，已清除上一局的背包观察和地图校准。";
        }
        else if (_update.Accepted && _update.RawScene == _update.StableScene &&
            (_update.StableScene is VisionScene.Map or VisionScene.Inventory or VisionScene.Loot ||
             _preparation is Preparation.None or Preparation.Quiet && _frame is { } hud && _readings.InField(hud)))
        {
            _runEndObserved = false;
            _coach.DismissRecap();
        }
    }
    private void BindFrameTarget(CaptureIdentity target)
    {
        // A paused editor can expire OCR without changing the actual capture source.
        // Preserve its newly trained calibration; the live landmark check still gates drawing.
        if (_boundTarget != target)
        {
            if (_boundTarget is not null) ResetExpedition();
            _boundTarget = target; _lastFrame = 0; InvalidateMap();
            if (_connected)
            {
                _ = Task.Run(WeaponTextReader.Prepare);
                _ = InstalledClient.Begin(newSource: true);
            }
            LeaveRite(); ResetOrb(); _passives.Clear(); _quote=null; _discard.Items.Clear(); _owned.Clear(); _slotStability.Clear();
            _confirmedLoot.Clear(); RenderInventory();
        }
        if (_vision.Target != target) { _vision.SetTarget(target); _visionEpoch++; _ocr.Reset(); }
    }
    private void UpdateOverlay(PixelFrame frame)
    {
        if (!_connected || !_capture.IsRunning || DesktopNative.GetForegroundWindow() != _windowHandle
            || !WindowCatalog.TryGetGeometry(_windowHandle, out var geometry) || geometry is null
            || _sceneChanging || _paused || _marking || _drawingRegion || _gameOverlayMode && (!_gameOverlayEnabled || !OverlayTargetAvailable(out _))) { _overlay.Hide(); return; }
        var fresh = CurrentOverlayObservation(frame, DateTimeOffset.UtcNow) && frame.Width == geometry.ClientBounds.Width && frame.Height == geometry.ClientBounds.Height;
        if (!fresh) { if (_gameOverlayMode) PresentGameCard(geometry.ClientBounds, GameCard(false)); else _overlay.Hide(); return; }
        if (SuppressPreparationOverlay)
        {
            _overlay.Hide();
            return;
        }
        if (_update.MapIsOpen && _calibration is not null && _marks.Count >= 2)
        {
            var anchors = _tracker.Track(frame);
            var projection = _calibration.Project(_mapId, _calibration.CoordinateSpace, frame.Target, NormalizedRect.FullFrame, [.. _marks.Select(mark => mark.Point)], anchors, frame.Revision, _geometryRevision, true);
            var marks = _marks.Select(mark => mark with { Point = _calibration.Transform(mark.Point) }).ToImmutableArray();
            if (!projection.IsValid && _mapAlignment is { } mapping && _calibration.Target == frame.Target && _calibration.MapId == _mapId)
            {
                marks = [.. marks.Select(mark => mark with { Point = mapping.Apply(mark.Point) })];
                var segments = marks.Zip(marks.Skip(1), (a,b) => MapCalibration.Clip(a.Point,b.Point,MapViewLandmarks.Panel))
                    .OfType<ProjectedSegment>().ToImmutableArray();
                if (!segments.IsEmpty) projection = new(true, segments, [], _geometryRevision);
            }
            if (projection.IsValid)
            {
                if (_gameOverlayMode) PresentGameCard(geometry.ClientBounds, new("地图路线 · " + _settings.Character, "下一站 · " + (_routePlan?.Stops.FirstOrDefault()?.Name ?? _marks.Skip(1).FirstOrDefault()?.Name ?? "已确认地标"), "已确认地标连线 · 地图关闭后自动隐藏", _overlayHelp), projection, marks);
                else _overlay.Present(geometry.ClientBounds, projection, marks, null);
                _routeState.Text = "已对齐 · 自动随地图开关显示";
            }
            else { if (_gameOverlayMode) PresentGameCard(geometry.ClientBounds, new("地图 · " + _settings.Character, "需要重新校准地图", "当前视图与已确认地标不匹配，路线已隐藏。", _overlayHelp)); else _overlay.Hide(); _routeState.Text = projection.Gaps.FirstOrDefault() ?? "需要重新校准地图"; }
        }
        else if (_gameOverlayMode && Coaching(RunSettings()) && _update.MapIsOpen && _update.RawScene == VisionScene.Map)
        {
            var card = GameCard(true);
            if (card.Coach is { Input.Fix: { } fix } decision && !card.Silent)
            {
                var visible = decision.Filter(fix).Geometry(frame.Revision);
                PresentGameCard(geometry.ClientBounds, card, visible.Projection, visible.Marks);
            }
            else PresentGameCard(geometry.ClientBounds, card);
        }
        else if (_gameOverlayMode && _update.MapIsOpen && _update.RawScene == VisionScene.Map && _mapDirection is { } direction && (direction.Journey.HasNext || direction.LabelsOnly) && _marks.Count == 0)
        {
            var card = GameCard(true);
            _routeState.Text=!direction.PlayerVisible ? direction.Guidance : direction.Journey.Endpoint>=0 ? "已指定终点 · "+direction.Journey.Points[direction.Journey.Endpoint].Name :
                "在预览地图上右键指定终点，沿途会优先补装备和等级。";
            if (card.Route is null) { PresentGameCard(geometry.ClientBounds,card); return; }
            var (projection,marks) = direction.Geometry(frame.Revision);
            PresentGameCard(geometry.ClientBounds,card,projection,marks);
        }
        else if (_gameOverlayMode) PresentGameCard(geometry.ClientBounds, GameCard(true));
        else if (_update.StableScene == VisionScene.Loot && _update.RawScene == VisionScene.Loot && _update.SelectedWeapon is { } candidate)
            _overlay.Present(geometry.ClientBounds, null, [], Advice(candidate));
        else _overlay.Hide();
    }

    private void LoadCatalog()
    {
        var path = Path.Combine(RepositoryPaths.FindRoot(), "local", "knowledge", "live-item-catalog.json");
        try
        {
            if (!File.Exists(path)) { _catalogState.Text = "缺少本地物品字典，名称需要手动确认。"; return; }
            if (new FileInfo(path).Length > 32_000_000) throw new InvalidOperationException("字典文件超过大小限制。");
            var result = ItemCatalog.Load(File.ReadAllText(path));
            if (!result.IsValid) throw new InvalidOperationException(string.Join(" ", result.Errors));
            _catalog = result.Catalog!;
            foreach (var binding in _settings.Bindings) _catalog = _catalog.WithConfirmedWeaponAlias(binding.ItemId, binding.VisibleName);
            _catalogState.Text = $"本地字典 {_catalog.Weapons.Length} 条武器、{_catalog.Effects.Length} 条词条 · 识别待实测";
        }
        catch (Exception ex) { _catalog = ItemCatalog.Empty; _catalogState.Text = "本地字典未启用。" + ex.Message; }
    }
    private sealed record Choice(string Id, string Display);
    private sealed record FamilyChoice(string Id, string Name);
    private void SaveChoices()
    {
        _visibleRite = null;
        ReplanCurrentFrame();
        RefreshExpedition();
        ShowOrbChoice();
        try { _settings.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _status.Text = "本次选择已生效，未能保存到本机。" + ex.Message; }
    }
    private void LoadGuidanceSources()
    {
        var path = Path.Combine(RepositoryPaths.FindRoot(), "local", "knowledge", "novice-guide-evidence.json");
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > 1_048_576) return;
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (document.RootElement.GetProperty("schemaVersion").GetInt32() != 1) return;
            var sources = document.RootElement.GetProperty("sources").EnumerateArray().ToDictionary(source => source.GetProperty("id").GetString()!, source => source.GetProperty("title").GetString()!, StringComparer.Ordinal);
            foreach (var rule in document.RootElement.GetProperty("rules").EnumerateArray())
                _guidanceSources[rule.GetProperty("id").GetString()!] = [.. rule.GetProperty("sourceIds").EnumerateArray().Select(id => sources.GetValueOrDefault(id.GetString()!, "")).Where(title => !string.IsNullOrWhiteSpace(title))];
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException) { _guidanceSources.Clear(); }
    }
    private IEnumerable<string> GuidanceTitles(ObservedWeapon weapon)
    {
        var character = RunSettings().Character;
        var rule = character switch { "追踪者" => "wylder-dual-greatsword-tactic", "铁眼" => "ironeye-bow-and-survival-tactic", "隐士" or "复仇者" => "caster-inventory-affects-route", _ => "" };
        return _guidanceSources.GetValueOrDefault(rule, []).Concat(_guidanceSources.GetValueOrDefault("effect-activation-position", []));
    }
    private void RefreshCatalogChoices() => _catalogChoice.ItemsSource = _catalog.Weapons.Select(entry => new Choice(entry.Id, entry.Name + " [" + entry.Id + "]")).ToArray();
    private void ConfirmAlias()
    {
        if (_catalogChoice.SelectedItem is not Choice choice || string.IsNullOrWhiteSpace(_correction.Text)) { _status.Text = "填写实际看见的完整名称，并选择对应物品。"; return; }
        try
        {
            _catalog = _catalog.WithConfirmedWeaponAlias(choice.Id, _correction.Text);
            _settings = _settings with { Bindings = [.. _settings.Bindings.Where(binding => ItemCatalog.Normalize(binding.VisibleName) != ItemCatalog.Normalize(_correction.Text)), new(choice.Id, _correction.Text)] };
            _settings.Save(); RebuildVision(); _status.Text = "已记录这次人工名称对应，下一帧重新识别。";
        }
        catch (Exception ex) { _status.Text = "名称对应未保存。" + ex.Message; }
    }
    private string? Family(ObservedWeapon weapon)
    {
        if (!string.IsNullOrWhiteSpace(weapon.WeaponFamily)) return weapon.WeaponFamily;
        var possible = _catalog.Weapons.Where(entry => weapon.PossibleCatalogIds.Contains(entry.Id)).ToArray();
        var families = possible.Select(entry => entry.Family).Distinct(StringComparer.Ordinal).ToArray();
        return possible.Length > 0 && families.Length == 1 ? families[0] : null;
    }
    private string Advice(ObservedWeapon weapon)
    {
        var opt = RunSettings();
        var plan = BuildGuide.Rank(opt, _owned.Where(i=>i.Weapon.Target==weapon.Target));
        var advice = LiveAdviceComposer.Compose(weapon with { WeaponFamily = Family(weapon) }, opt.Character, _owned, plan.Active.Spec.Family);
        if (OwnedPassiveTactic(weapon.Target) is {} tactic) advice+="\n已领取被动 · "+tactic;
        return _settings.CandidateContext == "shop" && _update.StableScene == VisionScene.Loot ? advice + "\n" + ShopAdvice(weapon) : advice;
    }
    private void RenderAdvice()
    {
        _advice.Children.Clear();
        if (_update.SelectedWeapon is not { } weapon || _update.StableScene is not (VisionScene.Loot or VisionScene.Inventory) || _update.RawScene != _update.StableScene)
        { _advice.Children.Add(Text("等待物品检视或装备详情。", 14)); return; }
        if (_update.StableScene == VisionScene.Loot) _advice.Children.Add(Text(_settings.CandidateContext switch { "shop" => "商店候选 · 尚未确认购买", "ground" => "地面候选 · 尚未确认拾取", "orb" => "球体候选 · 尚未确认获得", _ => "物品候选 · 尚未确认获得" }, 12));
        var pick = ExpeditionBuild.Decide(weapon, RunSettings(), _owned, _update.StableScene == VisionScene.Inventory,
            _orbMenuSeen ? _orb?.Choices : null);
        _advice.Children.Add(Text(pick.Action, 18, FontWeights.SemiBold));
        _advice.Children.Add(Text(pick.Reason, 14));
        _advice.Children.Add(Text(weapon.VisibleAffixes.Length > 0 ? "已看见词条\n" + string.Join("\n", weapon.VisibleAffixes.Select(affix => affix.Name)) : "实际词条尚未完整识别。", 13));
        var occurrence = _update.LootOccurrenceId is { } id ? _visionEpoch + ":" + id : null;
        if (!_orbMenuSeen && !OrbHeading(_document) && _update.StableScene == VisionScene.Loot && weapon.IsResolved && occurrence is not null && !_confirmedLoot.Contains(occurrence))
            _advice.Children.Add(Button("已实际领取（有空位或已选替换）", () =>
            {
                if (!_connected || _update.StableScene != VisionScene.Loot || _update.RawScene != VisionScene.Loot || _update.SelectedWeapon?.Fingerprint != weapon.Fingerprint || _visionEpoch + ":" + _update.LootOccurrenceId != occurrence || _capture.CurrentTarget != weapon.Target || DateTimeOffset.UtcNow - weapon.CapturedAt > TimeSpan.FromSeconds(2.5)) { ClearLiveAdvice("掉落画面已变化，请等待当前识别。"); return; }
                if (_settings.CandidateContext is not ("ground" or "shop")) { _status.Text="请先确认地面或商店来源，光球请使用同组比较。"; return; }
                if (_settings.CandidateContext=="shop" && !Affordable(weapon)) { _status.Text=ShopAdvice(weapon); return; }
                var discard=SelectedDiscard;
                if (!CanRecordWeapon(discard)) { _status.Text="背包已满或丢弃记录已变化，请核对实际替换。"; return; }
                if (_update.LootOccurrenceId is not { } currentOccurrence || !_vision.ConfirmLootPickup(currentOccurrence)) { ClearLiveAdvice("拾取观察已变化，请等待当前识别。"); return; }
                if (discard is not null) ForgetWeapon(discard);
                if (_confirmedLoot.Add(occurrence)) _owned.Add(new(weapon, "位置待确认", "loot:" + occurrence));
                _quote=null; _discard.SelectedIndex=0;
                _overlay.Hide(); RenderInventory(); RenderAdvice(); _status.Text = "已按你的确认记录获得，尚未推断手持位置或隐藏词条。";
            }));
        var details = new StackPanel();
        details.Children.Add(Text(Advice(weapon), 13));
        if (StaticArmory.Find(weapon) is { } baseline)
            details.Children.Add(Text($"本机资料 · 基础品质参考 {baseline.SuggestedLevel} 级。强化与可用等级请核对当前面板。",12));
        foreach (var visibleText in weapon.UnknownAffixText) details.Children.Add(Text("待核词条 · " + visibleText.Text, 12));
        foreach (var gap in weapon.Gaps) details.Children.Add(Text(gap, 12));
        details.Children.Add(Text(LiveAdviceComposer.SourceNote(GuidanceTitles(weapon)), 12));
        _advice.Children.Add(new Expander { Header = "依据与待确认信息", Content = details, Foreground = Palette.Muted });
        if (string.IsNullOrWhiteSpace(_correction.Text)) _correction.Text = weapon.NameEvidence.FirstOrDefault()?.Text ?? weapon.DisplayName;
    }
    private void RenderInventory()
    {
        ReplanCurrentFrame();
        RefreshExpedition();
        ShowOrbChoice();
        _inventory.Children.Clear();
        foreach (var passive in _passives) _inventory.Children.Add(Text("已领取被动 · "+passive.Name+"\n"+PassiveAdvice(passive),13));
        foreach (var owned in _owned.ToArray())
        {
            var slotId = owned.SlotId;
            var item = new StackPanel { Margin = new(0, 12, 0, 8) }; item.Children.Add(Text(owned.Weapon.DisplayName, 15)); item.Children.Add(Text(owned.Position + (owned.SlotId?.StartsWith("detail:", StringComparison.Ordinal) == true ? " · 详情观察，未定位格子" : ""), 12));
            var actions = new WrapPanel();
            foreach (var position in new[] { "主手", "副手", "携带" }) actions.Children.Add(Button(position, () =>
            {
                if (slotId is not null) SetOwnedPosition(slotId, position);
            }));
            actions.Children.Add(Button("移除", () =>
            {
                if (slotId is null) return;
                var index = _owned.FindIndex(item => item.SlotId == slotId);
                if (index < 0 || _owned.FindLastIndex(item => item.SlotId == slotId) != index) return;
                ForgetWeapon(_owned[index]); _overlay.Hide(); RenderInventory(); RenderAdvice();
            })); item.Children.Add(actions); _inventory.Children.Add(item);
        }
    }

    // A manual upgrade assertion describes the current main weapon only.
    // Never transfer it to a replacement, or to another copy in an unknown slot.
    private void ClearMainUpgrade()
    {
        var flag = BuildGuide.Materials[1];
        if (!_settings.Kit.Contains(flag)) return;
        _settings = _settings with { Kit = _settings.Kit.Remove(flag) };
        foreach (var input in _confirmedItems.Where(i => Equals(i.Content, flag))) input.IsChecked = false;
    }

    private bool ForgetWeapon(LiveOwned item)
    {
        if (!_owned.Remove(item)) return false;
        if (item.Position == "主手" || !_owned.Any(i => i.Position == "主手")) ClearMainUpgrade();
        DropManualInventory();
        return true;
    }

    internal bool SetOwnedPosition(string slotId, string position, long? expectedObservationRevision = null)
    {
        if (string.IsNullOrWhiteSpace(slotId) || position is not ("主手" or "副手" or "携带")) return false;
        var index = _owned.FindIndex(item => item.SlotId == slotId);
        if (index < 0 || _owned.FindLastIndex(item => item.SlotId == slotId) != index
            || expectedObservationRevision is { } revision && _owned[index].Weapon.FrameRevision != revision) return false;
        // A player confirmation describes position only. It cannot refresh source pixels
        // or turn a detail-only identity into proof of a distinct physical item.
        if ((_owned[index].Position == "主手") != (position == "主手")) ClearMainUpgrade();
        if (position is "主手" or "副手")
            for (var i = 0; i < _owned.Count; i++)
                if (i != index && _owned[i].Position == position)
                    _owned[i] = _owned[i] with { Position = "位置待确认", PositionConfirmedAt = null };
        _owned[index] = _owned[index] with { Position = position, PositionConfirmedAt = DateTimeOffset.UtcNow };
        _overlay.Hide(); RenderInventory(); RenderAdvice();
        return true;
    }

    private bool ObserveInventoryDetail(PixelFrame frame, VisionUpdate update)
    {
        if (!update.Accepted || update.RawScene != VisionScene.Inventory || update.StableScene != VisionScene.Inventory
            || update.SelectedWeapon is not { IsResolved: true } weapon || update.FrameRevision != frame.Revision
            || weapon.Target != frame.Target || weapon.FrameRevision != frame.Revision || weapon.CapturedAt != frame.CapturedAt) return false;
        if (InventoryCursor.Locate(frame, true) != null) return false;
        var cursor = _settings.InventoryListRegion is null && _document?.FrameRevision == frame.Revision
            ? InventoryCursor.Locate(frame) : null;
        if (cursor is null) return update.ConfirmedInventorySlot == null && ObserveDetail(weapon);
        return update.ConfirmedInventorySlot == cursor && ObserveSlot(cursor, weapon);
    }

    private bool ObserveSlot(string slot, ObservedWeapon weapon)
    {
        if (!weapon.IsResolved) return false;
        if (slot == "list-0" && _settings.AutoRole && _settings.PreferredBuild.Length==0 && _inferredRole.Length == 0 &&
            BuildGuide.StarterRole(weapon) is {Length:>0} role) _inferredRole=role;
        var index = _owned.FindIndex(i => i.SlotId == slot);
        if (BuildGuide.StarterRole(weapon) is { Length: > 0 } starter &&
            _owned.Any(item => item.SlotId != slot && BuildGuide.StarterRole(item.Weapon) == starter)) ClearInitial();
        if (InventoryCursor.Empty(weapon))
        {
            if (index < 0) return false;
            return ForgetWeapon(_owned[index]);
        }
        if (index >= 0 && _owned[index].Weapon.CatalogId == weapon.CatalogId)
        {
            var before = _owned[index];
            if (before.Weapon.Fingerprint == weapon.Fingerprint)
            {
                _owned[index] = before with { Weapon = weapon };
                return false;
            }
            // The same label can belong to a replacement. The visible upgrade
            // suffix still informs the build, old hand/affinity claims do not.
            if (before.Position == "主手" || !_owned.Any(i => i.Position == "主手")) ClearMainUpgrade();
            _owned[index] = new(weapon, "位置待确认", slot);
            DropManualInventory();
            return true;
        }

        // A reward and a slot inspection may describe the same copy. Never
        // manufacture a second physical instance from an unlocated observation.
        var unlocated = _owned.Where(i => i.Weapon.CatalogId == weapon.CatalogId
            && i.SlotId is { } id && !id.StartsWith("list-", StringComparison.Ordinal)).ToArray();
        if (unlocated.Length > 1) return false;
        var item = new LiveOwned(weapon, "位置待确认", slot);
        if (unlocated.Length == 1)
        {
            var prior = unlocated[0];
            if (prior.Weapon.Fingerprint == weapon.Fingerprint)
                item = prior with { SlotId = slot, Weapon = weapon, Techniques = [] };
            else if (prior.Position == "主手") ClearMainUpgrade();
            _owned.Remove(prior);
        }
        if (index >= 0)
        {
            ForgetWeapon(_owned.Single(i => i.SlotId == slot));
        }
        if (_owned.Count >= 6) return false;
        _owned.Add(item);
        return true;
    }

    private bool ObserveDetail(ObservedWeapon weapon)
    {
        if (!weapon.IsResolved || InventoryCursor.Empty(weapon)) return false;
        var slot = "detail:" + weapon.CatalogId;
        var index = _owned.FindIndex(item => item.SlotId == slot);
        if (index >= 0)
        {
            var changed = _owned[index].Weapon.Fingerprint != weapon.Fingerprint;
            if (changed && _owned[index].Position == "主手") ClearMainUpgrade();
            _owned[index] = changed ? new(weapon, "位置待确认", slot) : _owned[index] with { Weapon = weapon };
            return changed;
        }
        var existing=_owned.Where(item=>item.Weapon.Target==weapon.Target && item.Weapon.CatalogId==weapon.CatalogId).ToArray();
        if(existing is [var prior] && prior.SlotId=="manual:"+weapon.CatalogId)
        {
            // A manual entry has no prior pixels to contradict. A unique first
            // inspection enriches the same confirmation, never adds another copy.
            _owned[_owned.IndexOf(prior)] = prior with { Weapon = weapon, SlotId = slot, Techniques = [],
                Position = prior.Position == "手动确认持有" ? "位置待确认" : prior.Position };
            return true;
        }
        if (_owned.Count >= 6 || existing.Length>0) return false;
        _owned.Add(new(weapon, "位置待确认", slot));
        return true;
    }
    private void ClearMarks()
    {
        _labelPending=null; _editCheckpoint = null; _drawingRegion = false; _paused = false; _dragStart = null; _preview.ReleaseMouseCapture();
        _marks.Clear(); _anchorInputs.Clear(); _routeSession = null; _routePlan = null;
        _anchorNode.ItemsSource = null; _anchorNode.Visibility = Visibility.Collapsed;
        _mapId = "live-map-" + Guid.NewGuid().ToString("N"); _marking = false;
        InvalidateMap(); RenderMarks();
    }

    private void BeginMarks()
    {
        if (_frame is null || !_update.MapIsOpen) { _status.Text = "先打开游戏地图，待识别为地图后再标记。"; return; }
        BeginEditCheckpoint(); _paused = true; _marking = true; _drawingRegion = false; _overlay.Hide(); _anchorInputs.Clear();
        if (_routeSession is null) { _marks.Clear(); RenderMarks(); }
        _status.Text = _routeSession is null ? "在预览地图依次点当前位置附近的固定地形、下一站和第三处非共线地标，避开闪烁标记。每段连接由你确认；不会推断真实道路。" : "选择路线节点并点击对应的固定地图地标，避开闪烁标记，至少三处非共线位置，然后完成标定。";
    }
    private NormalizedPoint? PointAt(Point point)
    {
        if (_frame is null || _preview.ActualWidth <= 0 || _preview.ActualHeight <= 0) return null;
        var scale = Math.Min(_preview.ActualWidth / _frame.Width, _preview.ActualHeight / _frame.Height);
        var width = _frame.Width * scale; var height = _frame.Height * scale;
        var x = (point.X - (_preview.ActualWidth - width) / 2) / width; var y = (point.Y - (_preview.ActualHeight - height) / 2) / height;
        var normalized = new NormalizedPoint(x, y); return normalized.IsValid ? normalized : null;
    }
    private void PreviewDown(object sender, MouseButtonEventArgs e)
    {
        var point = PointAt(e.GetPosition(_preview)); if (point is null) return;
        if (_drawingRegion) { _dragStart = point; _preview.CaptureMouse(); e.Handled = true; return; }
        if (!_marking) return;
        if (_routeSession is not null && _anchorNode.SelectedItem is MapNode node && node.Position is not null)
        {
            _anchorInputs.RemoveAll(anchor => anchor.Id == node.Id);
            _anchorInputs.Add(new(node.Id, new(node.Position.X, node.Position.Y), point.Value));
            _status.Text = "已标定 " + node.Name + "。继续选择其他节点并点击实际位置，至少三处非共线地标。"; return;
        }
        if (_marks.Count >= 8) { _status.Text = "基础版每次最多标记八处，短路线建议控制在四处以内。"; return; }
        _marks.Add(new(_marks.Count == 0 ? "当前位置" : "地标 " + _marks.Count, point.Value)); RenderMarks();
        _status.Text = "已标记 " + _marks.Count + " 处。至少三处非共线地标，完成后点击完成标定。";
    }
    private void PreviewUp(object sender, MouseButtonEventArgs e)
    {
        if (!_drawingRegion || _dragStart is not { } start) return;
        _preview.ReleaseMouseCapture(); var end = PointAt(e.GetPosition(_preview)); _dragStart = null;
        if (end is null) return;
        var region = new NormalizedRect(Math.Min(start.X, end.Value.X), Math.Min(start.Y, end.Value.Y), Math.Abs(start.X - end.Value.X), Math.Abs(start.Y - end.Value.Y));
        if (!region.IsValid || region.Width < .01 || region.Height < .01) { _status.Text = "框选区域太小，请重新拖选。"; return; }
        if (_labelPending is { } patch)
        {
            try
            {
                if (_frame is null || _frame.Target != _capture.CurrentTarget) throw new ArgumentException("窗口已改变，请重新框选。");
                _mapIcons.Symbols=_mapIcons.Symbols.Learn(_frame,region,patch.Id,patch.Display);
                _status.Text="图标已记录在本机。重新打开地图即可识别。";
                _labelPending=null;
                _drawingRegion=false; _paused=false; _editCheckpoint=null;
                if (_lastMapDirection is { } before) _lastMapDirection=before with {ScannedAt=default};
                _mapDirection=null; _journeyRevision++;
            }
            catch (Exception ex) when (ex is ArgumentException or System.IO.IOException or UnauthorizedAccessException)
            { CancelEditing(); _status.Text=ex.Message; }
            return;
        }
        switch (_regionKind.SelectedIndex)
        {
            case 0: _settings = _settings with { MapRegion = region }; _header = TrainHeader(_frame!, region); break;
            case 1: _settings = _settings with { LootRegion = region }; break;
            case 2: _settings = _settings with { InventoryRegion = region }; break;
            case 3: _settings = _settings with { LootNameRegion = region }; break;
            case 4: _settings = _settings with { InventoryNameRegion = region }; break;
            case 5: _settings = _settings with { LootAffixRegion = region }; break;
            case 6: _settings = _settings with { InventoryAffixRegion = region }; break;
            case 7: _settings = _settings with { InventoryListRegion = region }; break;
        }
        _drawingRegion = false;
        if (!TryApplySettings()) { var failure = _status.Text; CancelEditing(); _status.Text = failure; return; }
        _paused = false; _editCheckpoint = null; _status.Text = "区域已更新，自动识别继续。地图标题图像仅在本次运行中使用。";
    }
    private static HeaderTemplate? TrainHeader(PixelFrame frame, NormalizedRect region)
    {
        var values = ImmutableArray.CreateBuilder<byte>(); var pixels = frame.Bgra.Span;
        for (var y = 0; y < 20; y++) for (var x = 0; x < 48; x++)
        {
            var px = Math.Clamp((int)((region.X + (x + .5) / 48 * region.Width) * frame.Width), 0, frame.Width - 1);
            var py = Math.Clamp((int)((region.Y + (y + .5) / 20 * region.Height) * frame.Height), 0, frame.Height - 1); var offset = py * frame.Stride + px * 4;
            values.Add((byte)(.114 * pixels[offset] + .587 * pixels[offset + 1] + .299 * pixels[offset + 2]));
        }
        if (values.All(value => value == values[0])) return null;
        return new() { Region = region, Width = 48, Height = 20, Grayscale = values.ToImmutable(), MinimumCorrelation = .97, TrainingIdentity = frame.Target.TargetId + "/" + frame.Revision };
    }
    private void ApplySettings() => TryApplySettings();
    private bool TryApplySettings()
    {
        try
        {
            var next = _settings with { MapKeywords = _mapWords.Text, LootKeywords = _lootWords.Text, InventoryKeywords = _inventoryWords.Text, Character = _characters.SelectedItem as string ?? _settings.Character, Language = _languages.SelectedItem as string, InventoryColumns = _inventoryLayout.SelectedIndex + 1 };
            VisionCoordinator.ValidateProfile(next.Profile(_profileRevision + 1, _header)); next.Save(); _settings = next; RebuildVision(); _status.Text = "识别设置已保存到本机。"; return true;
        }
        catch (Exception ex) { _status.Text = "识别设置未生效。" + ex.Message; return false; }
    }
    private SceneProfile CurrentProfile() => _settings.Profile(_profileRevision, _header) with { MapControls = _mapIcons.Controls };

    private void RebuildVision()
    {
        _profileRevision++; _visionEpoch++; _slotStability.Clear(); _ocr.Reset(); _vision = new(CurrentProfile(), _catalog);
        if (_frame is not null) _vision.SetTarget(_frame.Target); LeaveRite(); _update = new(); _lastFrame = 0; _overlay.Hide();
    }
    private void Calibrate()
    {
        if (!_marking || _frame is null || (_routeSession is null ? _marks.Count < 3 : _anchorInputs.Count < 3)) { _status.Text = "先点击标记本局路线，再标记三处非共线固定地标。"; return; }
        try
        {
            var anchors = _routeSession is null ? _marks.Take(3).Select((mark, index) => new MapAnchor("landmark-" + index, mark.Point, mark.Point)).ToImmutableArray() : _anchorInputs.Take(3).ToImmutableArray();
            var result = MapCalibration.Create(_mapId, _routeSession is null ? MapCoordinateSpace.CurrentCapturedView : MapCoordinateSpace.KnownGameMap, _frame.Target, NormalizedRect.FullFrame, anchors, _frame.Revision);
            if (!result.IsValid) throw new InvalidOperationException(string.Join(" ", result.Errors));
            _tracker.Train(_frame, anchors); _calibration = result.Calibration; _geometryRevision++;
            _marking = false; _paused = false; _editCheckpoint = null; _routeState.Text = "标定完成，正在核对当前地图视图。";
            _status.Text = "地图开关后自动显示或隐藏。缩放后会跟踪地标，切换地图层后请重新核对。";
        }
        catch (Exception ex) { InvalidateMap(); _status.Text = "标定未完成。" + ex.Message; }
    }
    private void RenderMarks()
    { _marksPanel.Children.Clear(); _marksPanel.Children.Add(Text(string.Join("  →  ", _marks.Select(mark => mark.Name)), 13)); }
    private void InvalidateMap() { _preparation = Preparation.None; _pendingMap=null;_sceneChanging=false; _board?.ClearMap(); _mapAlignment = null; _fieldJourney = null; _lastMapDirection = _mapDirection = null; _calibration = null; _tracker.Clear(); _overlay.Hide(); _routeState.Text = "地图需要本局标定"; }
    private void ImportRoute()
    {
        var dialog = new OpenFileDialog { Title = "选择真实手动会话", Filter = "会话 JSON|*.json" }; if (dialog.ShowDialog(this) != true) return;
        try
        {
            if (new FileInfo(dialog.FileName).Length > 1_048_576) throw new InvalidOperationException("会话超过大小限制。");
            var result = SessionImporter.Load(File.ReadAllText(dialog.FileName));
            if (!result.IsValid || result.Session?.SourceMode != "manual") throw new InvalidOperationException("只能导入来源明确的真实手动会话，合成示例不能叠到游戏上。");
            var plan = RoutePlanner.Plan(result.Session);
            if (plan.Stops.IsEmpty || !plan.HasDrawablePath) throw new InvalidOperationException("会话缺少可规划的真实路线、连接或坐标。");
            _routeSession = result.Session; _routePlan = plan; _marks.Clear(); _anchorInputs.Clear(); InvalidateMap();
            _mapId = result.Session.MapId;
            foreach (var id in _routePlan.PathNodeIds)
            { var node = result.Session.Nodes.First(node => node.Id == id); _marks.Add(new(node.Name, new(node.Position!.X, node.Position.Y))); }
            _anchorNode.ItemsSource = result.Session.Nodes.Where(node => node.Position is not null && node.Day == result.Session.Day).ToArray(); _anchorNode.SelectedIndex = 0; _anchorNode.Visibility = Visibility.Visible; RenderMarks();
            _status.Text = "真实路线已读取。先在游戏地图标定对应地标；基础版不会猜测原生坐标到画面的关系。";
        }
        catch (Exception ex) { _status.Text = "路线未导入。" + ex.Message; }
    }
    private void SaveDiagnostic()
    {
        if (_frame is null) { _status.Text = "没有可保存的所选窗口画面。"; return; }
        try
        {
            var folder = Path.Combine(RepositoryPaths.FindRoot(), "local", "diagnostics"); Directory.CreateDirectory(folder);
            var stem = "game-" + DateTimeOffset.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
            var path = Path.Combine(folder, stem + ".png"); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(Bitmap(_frame)));
            using (var output = File.Open(path, FileMode.CreateNew)) encoder.Save(output);
            var matchingOcr = _document is not null && _document.Target == _frame.Target && _document.FrameRevision == _frame.Revision && _document.ProfileRevision == _profileRevision;
            File.WriteAllText(Path.Combine(folder, stem + ".json"), JsonSerializer.Serialize(new { target = _frame.Target, _frame.Width, _frame.Height, _frame.Revision, _frame.CapturedAt, scene = matchingOcr ? _update.StableScene.ToString() : "PendingOcr", profileRevision = _profileRevision, ocrMatchesImage = matchingOcr, ocrFrameRevision = _document?.FrameRevision, lines = matchingOcr ? _document?.Lines : null }, new JsonSerializerOptions { WriteIndented = true }));
            _status.Text = "已按你的操作保存一张所选窗口画面及识别结果到 " + folder;
        }
        catch (Exception ex) { _status.Text = "诊断画面未保存。" + ex.Message; }
    }
    private void ClearLiveAdvice(string status)
    {
        _pendingMap=null;_sceneChanging=false;_mapDirection=null; _fieldJourney=null; _mapAlignment=null; _slotStability.Clear();
        _lastMapDirection = _lastMapDirection?.PauseArrival(lost: true);
        _capture.SetIdle(false); _preparation = Preparation.None; _overlay.Hide(); LeaveRite(); _update = _vision.LoseSource(status); _lastGoodObservation = default; _state.Text = status; RefreshExpedition(); RenderAdvice();
    }
    private void ObserveInventoryList(PixelFrame frame, OcrDocument document)
    {
        if (_settings.InventoryListRegion is not { } region) return;
        var columns = Math.Clamp(_settings.InventoryColumns, 1, 3); var rows = 6 / columns;
        var bySlot = document.Lines.Where(line => region.Contains(line.Bounds.Center))
            .Select(line => (Line: line, Match: _catalog.ResolveWeapon(line.Text)))
            .Where(item => item.Match.PossibleIds.Length > 0)
            .GroupBy(item => "list-" + (Math.Clamp((int)((item.Line.Bounds.Center.Y - region.Y) / region.Height * rows), 0, rows - 1) * columns + Math.Clamp((int)((item.Line.Bounds.Center.X - region.X) / region.Width * columns), 0, columns - 1)));
        var visible = new HashSet<string>(StringComparer.Ordinal); var changed = false;
        foreach (var group in bySlot)
        {
            visible.Add(group.Key); var distinct = group.Select(item => ItemCatalog.Normalize(item.Line.Text)).Distinct().ToArray();
            if (distinct.Length != 1) { _slotStability.Remove(group.Key); continue; }
            var count = _slotStability.TryGetValue(group.Key, out var prior) && prior.Name == distinct[0] ? prior.Count + 1 : 1;
            _slotStability[group.Key] = (distinct[0], count); if (count < 2) continue;
            var pair = group.First(); var id = pair.Match.Entry?.Id; var family = pair.Match.Entry?.Family;
            var observed = new ObservedWeapon
            {
                CatalogId = id, DisplayName = pair.Line.Text, VisibleUpgradeSuffix = pair.Match.VisibleUpgradeSuffix, WeaponFamily = family, AliasVerified = pair.Match.Kind == CatalogMatchKind.Verified,
                PossibleCatalogIds = pair.Match.PossibleIds, NameEvidence = [new(pair.Line.Text, pair.Line.Bounds, pair.Line.Confidence)],
                Target = frame.Target, FrameRevision = frame.Revision, CapturedAt = frame.CapturedAt, Fingerprint = distinct[0],
                CatalogBuild = _catalog.Build, CatalogFingerprint = _catalog.SourceFingerprint, Gaps = ["来源为当前六格名称列表；没有推断该格隐藏词条或手持位置。"]
            };
            changed |= ObserveSlot(group.Key, observed);
        }
        foreach (var slot in _slotStability.Keys.Where(slot => !visible.Contains(slot)).ToArray()) _slotStability.Remove(slot);
        if (changed) RenderInventory();
    }
    private void CloseAll()
    {
        if (_closed) return; StopGameOverlay(); _closed = true; _timer.Stop(); _shutdown.Cancel(); _runId++;
        _capture.Stop(); _capture.Dispose(); _ocr.Dispose(); _overlay.Close(); _shutdown.Dispose();
    }
    internal string RunUiSmoke()
    {
        var checks = new List<string>();
        void Check(bool passed, string label) { if (!passed) throw new InvalidOperationException(label); checks.Add("PASS " + label); }
        ShowActivated = false; ShowInTaskbar = false; WindowStartupLocation = WindowStartupLocation.Manual; Left = -16000; Top = -16000; Show(); UpdateLayout();
        Check(!_connected && !_capture.IsRunning && !_overlay.IsVisible, "live host starts disconnected with no game capture");
        Check(_settings.Profile(1).Anchors.Select(a => a.Scene).ToHashSet().SetEquals([VisionScene.Map, VisionScene.Inventory, VisionScene.Loot, VisionScene.Results, VisionScene.Relics]), "map, loot, inventory and results profile is configured");
        Check(_catalog.Weapons.Length > 0 || _catalogState.Text.Contains("缺少") || _catalogState.Text.Contains("未启用"), "local catalog is loaded or its absence is explicit");
        var target = new CaptureIdentity("self-ui-check", "own synthetic test", Environment.ProcessId, 320, 240);
        var bytes = new byte[320 * 240 * 4]; var random = new Random(714);
        random.NextBytes(bytes); for (var i = 3; i < bytes.Length; i += 4) bytes[i] = 255;
        var frame = new PixelFrame(320, 240, 320 * 4, bytes, 1, DateTimeOffset.UtcNow, target);
        var legacy = new LiveSettings { LootKeywords = "获得|丢弃|PICK UP" }.Profile(1);
        Check(VisionCoordinator.Classify(frame, [new("替换 关闭 丢弃 详细信息", new(.02,.91,.26,.04))], legacy) == VisionScene.Inventory,
            "the equipment discard action cannot turn an equipment footer into a loot scene");
        var prompt = new OcrLine("捡拾道具", new(.49,.80,.04,.02));
        Check(legacy.DetailRegions(VisionScene.Loot, [prompt]).Name != NormalizedRect.FullFrame
            && legacy.DetailRegions(VisionScene.Loot, []).Name == NormalizedRect.FullFrame, "ground-name crop applies only to a current pickup prompt");
        var lootScene = VisionCoordinator.Classify(frame, [new("获得", new(.6, .7, .2, .05)), new("装备详情", new(.05, .05, .2, .05))], new LiveSettings().Profile(1));
        Check(lootScene == VisionScene.Loot, "equipment-details button text does not masquerade as the inventory title");
        var points = ImmutableArray.Create(new MapAnchor("a", new(.25, .25), new(.25, .25)), new MapAnchor("b", new(.75, .3), new(.75, .3)), new MapAnchor("c", new(.4, .75), new(.4, .75)));
        var tracker = new MapPatchTracker(); tracker.Train(frame, points);
        Check(tracker.Track(frame).Length == 3, "live landmark tracker recognizes its own reference pixels");
        var blank = new PixelFrame(320, 240, 320 * 4, new byte[bytes.Length], 2, DateTimeOffset.UtcNow, target);
        Check(tracker.Track(blank).IsEmpty, "unmatched image cannot retain calibrated landmarks");
        var replacement = new PixelFrame(320, 240, 320 * 4, bytes, 3, DateTimeOffset.UtcNow, target with { Generation = 2 });
        Check(tracker.Track(replacement).IsEmpty, "capture generation replacement invalidates landmark patches");
        BindFrameTarget(target);
        _calibration = MapCalibration.Create("ui-check", MapCoordinateSpace.CurrentCapturedView, target, NormalizedRect.FullFrame, points, frame.Revision).Calibration;
        var editorCalibration = _calibration;
        ClearLiveAdvice("paused editor expired"); BindFrameTarget(target);
        Check(editorCalibration is not null && ReferenceEquals(_calibration, editorCalibration), "same capture after paused OCR expiry preserves editor calibration");
        BindFrameTarget(target with { Generation = 2 });
        Check(_calibration is null, "actual source generation replacement clears calibration");
        var detail = new ObservedWeapon { CatalogId = "own-fixture", AliasVerified = true, DisplayName = "own test item", Target = target, Fingerprint = "name-only" };
        ObserveDetail(detail); ObserveDetail(detail with { Fingerprint = "same-item-more-affix-evidence" });
        Check(_owned.Count == 1 && _owned[0].Weapon.Fingerprint == "same-item-more-affix-evidence", "updated details enrich one unresolved slot without inventing another physical weapon");
        LeaveRite(); ResetOrb(); _passives.Clear(); _quote=null; _discard.Items.Clear(); _owned.Clear();
        var firstDetail = detail with { FrameRevision = frame.Revision, CapturedAt = frame.CapturedAt };
        var inventoryUpdate = new VisionUpdate { Accepted = true, RawScene = VisionScene.Inventory, StableScene = VisionScene.Inventory, FrameRevision = frame.Revision, SelectedWeapon = firstDetail };
        ObserveInventoryDetail(frame, inventoryUpdate);
        var laterFrame = new PixelFrame(frame.Width, frame.Height, frame.Stride, bytes, frame.Revision + 1, frame.CapturedAt.AddMilliseconds(100), target);
        var laterDetail = firstDetail with { Target = laterFrame.Target, FrameRevision = laterFrame.Revision, CapturedAt = laterFrame.CapturedAt };
        var laterUpdate = inventoryUpdate with { FrameRevision = laterFrame.Revision, SelectedWeapon = laterDetail };
        ObserveInventoryDetail(laterFrame, laterUpdate);
        Check(_owned.Count == 1 && _owned[0].Weapon.Fingerprint == firstDetail.Fingerprint && _owned[0].Weapon.Target == laterFrame.Target && _owned[0].Weapon.FrameRevision == laterFrame.Revision && _owned[0].Weapon.CapturedAt == laterFrame.CapturedAt && _owned[0].Position == "位置待确认" && _owned[0].SlotId == "detail:" + detail.CatalogId, "unchanged inventory detail refreshes frame provenance without adding a copy or assigning a physical slot");
        var keptDetail = _owned[0];
        var rejectedDetailUpdates = !ObserveInventoryDetail(laterFrame, laterUpdate with { RawScene = VisionScene.Loot })
            && !ObserveInventoryDetail(laterFrame, laterUpdate with { Accepted = false })
            && !ObserveInventoryDetail(laterFrame, laterUpdate with { SelectedWeapon = laterDetail with { CatalogId = null } })
            && !ObserveInventoryDetail(laterFrame, laterUpdate with { SelectedWeapon = laterDetail with { Target = target with { Generation = 2 } } });
        Check(rejectedDetailUpdates && _owned.Count == 1 && ReferenceEquals(_owned[0], keptDetail), "cross-scene, rejected, unresolved and different-source details cannot refresh owned observations");
        LeaveRite(); ResetOrb(); _passives.Clear(); _quote=null; _discard.Items.Clear(); _owned.Clear();
        var oldWeapon = firstDetail with { CapturedAt = firstDetail.CapturedAt.AddMinutes(-3) };
        var secondWeapon = laterDetail with { CatalogId = "other-own-fixture" };
        var oldSlotId = "detail:" + oldWeapon.CatalogId;
        _owned.Add(new(oldWeapon, "位置待确认", oldSlotId));
        _owned.Add(new(secondWeapon, "主手", "other-slot", DateTimeOffset.UtcNow));
        var assignedMain = SetOwnedPosition(oldSlotId, "主手", oldWeapon.FrameRevision);
        Check(assignedMain && _owned.Count == 2 && ReferenceEquals(_owned[0].Weapon, oldWeapon) && _owned[0].SlotId == oldSlotId && _owned[0].Position == "主手" && _owned[0].PositionConfirmedAt is not null && ReferenceEquals(_owned[1].Weapon, secondWeapon) && _owned[1].Position == "位置待确认" && _owned[1].PositionConfirmedAt is null, "explicit position confirmation preserves old weapon provenance and detail identity while clearing the prior same-hand assignment");
        var confirmedMain = _owned[0]; var clearedOther = _owned[1];
        var refusedPositions = !SetOwnedPosition("missing-slot", "主手")
            && !SetOwnedPosition("other-slot", "主手", secondWeapon.FrameRevision + 1)
            && !SetOwnedPosition(oldSlotId, "invalid-position");
        Check(refusedPositions && _owned.Count == 2 && ReferenceEquals(_owned[0], confirmedMain) && ReferenceEquals(_owned[1], clearedOther), "missing slots, stale expected revisions and unsupported positions cannot alter the confirmed main hand");
        LeaveRite(); ResetOrb(); _passives.Clear(); _quote=null; _discard.Items.Clear(); _owned.Clear();
        var regions = new LiveSettings { LootAffixRegion = new(.1, .2, .2, .2), InventoryAffixRegion = new(.6, .2, .2, .2) }.Profile(1);
        Check(regions.LootItemAffixRegion != regions.InventoryItemAffixRegion, "loot and inventory effects retain independent calibrated regions");
        _routeSession = SampleSession.Create(); _marks.Add(new("fixture", new(.5, .5))); ClearMarks();
        Check(_routeSession is null && _marks.Count == 0 && _anchorNode.Visibility == Visibility.Collapsed, "clearing an imported route restores current-view marking mode");
        _owned.Add(new(detail, "主手", "test-slot"));
        _boundTarget = frame.Target;
        _frame = frame;
        _update = new() { Accepted = true, FrameRevision = frame.Revision, RawScene = VisionScene.Results, StableScene = VisionScene.Results };
        ObserveRunBoundary();
        Check(_owned.Count == 0 && _calibration is null && _runEndObserved, "actual results state clears prior-outing inventory and geometry once");
        var region = new NormalizedRect(.1, .1, .3, .3);
        var outside = new OcrLine("outside", new(.7, .7, .1, .1));
        var inside = new OcrLine("partial", new(.2, .2, .1, .05));
        var focused = new OcrLine("full item", inside.Bounds);
        var basis = new OcrDocument(target, frame.Revision, frame.CapturedAt, [outside, inside], 4);
        var merged = LiveOcrPipeline.MergeFocused(basis, basis with { Lines = [focused, focused] }, region);
        Check(merged.Target == target && merged.FrameRevision == basis.FrameRevision && merged.CapturedAt == basis.CapturedAt && merged.ProfileRevision == 4 && merged.Lines.SequenceEqual(new[] { outside, focused }), "focused OCR keeps coordinates and source while replacing a partial line");
        var refusedOtherFrame = false;
        try { LiveOcrPipeline.MergeFocused(basis, basis with { FrameRevision = basis.FrameRevision + 1 }, region); } catch (InvalidOperationException) { refusedOtherFrame = true; }
        Check(refusedOtherFrame && ReferenceEquals(LiveOcrPipeline.MergeFocused(basis, basis with { Lines = [] }, region), basis), "OCR merge rejects cross-frame text and empty crops retain existing evidence");
        LiveAdviceComposer.RunSmokeChecks(Check);
        _frame = frame;
        var center = PointAt(new Point(_preview.ActualWidth / 2, _preview.ActualHeight / 2));
        Check(center is { } p && Math.Abs(p.X - .5) < .001 && Math.Abs(p.Y - .5) < .001, "preview letterboxing maps to normalized client coordinates");
        _update = new() { StableScene = VisionScene.Loot, RawScene = VisionScene.Loot };
        ClearLiveAdvice("check source lost");
        Check(_update.SelectedWeapon is null && _update.SuppressOverlay && !_overlay.IsVisible, "source loss clears actionable loot and overlay");
        _frame = null; _state.Text = "未连接游戏"; _status.Text = "先启动游戏，刷新后选择游戏窗口。";
        UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96, PixelFormats.Pbgra32); bitmap.Render(this);
        var folder = Path.Combine(RepositoryPaths.FindRoot(), "local", "validation"); Directory.CreateDirectory(folder);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = File.Create(Path.Combine(folder, "live-editor.png"))) encoder.Save(stream);
        checks.Add("LIMIT own UI/pixel checks only; no real game window was connected by this smoke.");
        return string.Join(Environment.NewLine, checks);
    }
    internal static BitmapSource Bitmap(PixelFrame frame)
    { var bitmap = BitmapSource.Create(frame.Width, frame.Height, 96, 96, PixelFormats.Bgra32, null, frame.Bgra.ToArray(), frame.Stride); bitmap.Freeze(); return bitmap; }
    private static string SceneName(VisionScene scene) => scene switch { VisionScene.Relics => "遗物仪式", VisionScene.Map => "地图已打开", VisionScene.Loot => "物品检视", VisionScene.Inventory => "背包装备", VisionScene.Results => "本局已结束", VisionScene.Gameplay => "游玩中", _ => "场景待确认" };
    private static TextBlock Text(string value, double size, FontWeight? weight = null) => new() { Text = value, FontSize = size, FontWeight = weight ?? FontWeights.Normal, Foreground = Palette.Text, TextWrapping = TextWrapping.Wrap, Margin = new(0, 4, 0, 7) };
    private static Button Button(string value, Action action)
    { var button = new Button { Content = value }; button.Click += (_, _) => action(); return button; }
}
