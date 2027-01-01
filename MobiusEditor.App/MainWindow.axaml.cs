using System;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using MobiusEditor.Headless;
using MobiusEditor.Shell;
using MobiusEditor.Utility;

namespace MobiusEditor.App
{
    public partial class MainWindow : Window
    {
        private EditorSession session;
        private MapDocument document;
        private object paletteForPlugin;
        private object fittedForPlugin;
        private WriteableBitmap frameBitmap;
        private System.Drawing.Point? lastPaintCell;
        private bool painting, erasing;
        private object selectedObject;
        private bool updatingProperties;
        private MobiusEditor.Shell.HousePicker placementHouses, propertyHouses;
        private MobiusEditor.Shell.TypePicker propertyTypes;
        private System.Drawing.Point? pointerSubPixel;
        private object dragObject;
        private System.Drawing.Point? dragStartCell;

        /// <summary>The open document; the window is a thin skin over it (tests reach through here).</summary>
        public MapDocument Document => document;

        public MainWindow() : this(Array.Empty<string>()) { }

        private readonly string settingsFile;
        private EditorChoice choice;

        private readonly UpdateCheck updates;

        /// <summary>The settings file keeps the choice of game and mods between runs. Only a window given an update check asks for updates by itself.</summary>
        public MainWindow(string[] args, string settingsFile = null, UpdateCheck updates = null)
        {
            this.updates = updates ?? new UpdateCheck(AppVersion);
            this.settingsFile = settingsFile ?? EditorChoice.DefaultFile;
            InitializeComponent();
            Title = AppName;
            ModsButton.Click += async (s, e) => await ChooseGameAndModsAsync();
            SaveButton.Click += async (s, e) => await SaveAsync();
            NewButton.Click += async (s, e) => { if (await MayDiscardAsync()) OpenNewMapDialog(); };
            OpenButton.Click += async (s, e) => await OpenAsync();
            SaveAsButton.Click += async (s, e) => await SaveAsAsync();
            AddMapButton.Click += async (s, e) => await AddMapAsync();
            ZoomInButton.Click += (s, e) => Zoom(2.0);
            ZoomOutButton.Click += (s, e) => Zoom(0.5);
            UndoButton.Click += (s, e) => document?.Undo();
            RedoButton.Click += (s, e) => document?.Redo();
            SettingsButton.Click += (s, e) => OpenSettingsDialog();
            TriggersButton.Click += (s, e) => OpenTriggersDialog();
            TeamsButton.Click += (s, e) => OpenTeamsDialog();
            // One brush at a time: picking in one palette clears the others. The cell-trigger
            // and waypoint brushes also switch their indicator layer on while active.
            TemplatePalette.SelectionChanged += (s, e) => { if (TemplatePalette.SelectedItem != null) ClearOtherBrushes(TemplatePalette); };
            TerrainPalette.SelectionChanged += (s, e) => { if (GuardHeader(TerrainPalette)) return; if (TerrainPalette.SelectedItem != null) ClearOtherBrushes(TerrainPalette); };
            OverlayPalette.SelectionChanged += (s, e) => { if (GuardHeader(OverlayPalette)) return; if (OverlayPalette.SelectedItem != null) ClearOtherBrushes(OverlayPalette); };
            BuildingPalette.SelectionChanged += (s, e) => { if (GuardHeader(BuildingPalette)) return; if (BuildingPalette.SelectedItem != null) ClearOtherBrushes(BuildingPalette); };
            UnitPalette.SelectionChanged += (s, e) => { if (GuardHeader(UnitPalette)) return; if (UnitPalette.SelectedItem != null) ClearOtherBrushes(UnitPalette); };
            InfantryPalette.SelectionChanged += (s, e) => { if (GuardHeader(InfantryPalette)) return; if (InfantryPalette.SelectedItem != null) ClearOtherBrushes(InfantryPalette); };
            SmudgePalette.SelectionChanged += (s, e) => { if (SmudgePalette.SelectedItem != null) ClearOtherBrushes(SmudgePalette); };
            // The eraser keeps the brush selection — the brush says WHAT gets erased; picking
            // a brush returns to paint mode.
            EraserButton.IsCheckedChanged += (s, e) => GhostBorder.IsVisible = false;
            HouseCombo.SelectionChanged += (s, e) =>
            {
                if (document?.Map != null && placementHouses?.At(HouseCombo.SelectedIndex) is MobiusEditor.Model.HouseType house)
                {
                    document.PlacementHouse = house;
                }
            };
            PaletteSearch.TextChanged += (s, e) => ApplyPaletteFilters();
            CellTriggerPalette.SelectionChanged += (s, e) => { if (CellTriggerPalette.SelectedItem != null) ClearOtherBrushes(CellTriggerPalette); UpdateIndicatorLayers(); };
            WaypointPalette.SelectionChanged += (s, e) => { if (WaypointPalette.SelectedItem != null) ClearOtherBrushes(WaypointPalette); UpdateIndicatorLayers(); };
            WireProperties();
            // Pointer handling lives on the panel, whose coordinates are map-absolute in both
            // render modes (the image itself shifts around inside it in viewport mode).
            MapPanel.PointerPressed += OnPointerPressed;
            MapPanel.PointerReleased += OnPointerReleased;
            MapPanel.PointerMoved += OnPointerMoved;
            MapPanel.PointerWheelChanged += OnWheel;
            MapPanel.PointerExited += (s, e) => GhostBorder.IsVisible = false;
            Scroller.ScrollChanged += (s, e) => { if (viewportMode && document != null && document.IsOpen) PresentViewportIfMoved(); };
            UpdatesButton.Click += (s, e) => OpenUpdatesDialog();
            UpdateShowButton.Click += (s, e) => { UpdateBar.IsVisible = false; OpenUpdatesDialog(); };
            UpdateHideButton.Click += (s, e) => UpdateBar.IsVisible = false;
            Opened += (s, e) => StartSession(args);
            if (updates != null) Opened += async (s, e) => await MentionUpdateAsync();
        }

        public static Version AppVersion { get; } = typeof(MainWindow).Assembly.GetName().Version;

        /// <summary>The editor's name and version.</summary>
        public static string AppName { get; } = "C&C Map Editor " + AppVersion.ToString(3);

        /// <summary>Opens the update dialog; returned for the headless tests.</summary>
        public UpdateWindow OpenUpdatesDialog()
        {
            UpdateWindow dialog = new UpdateWindow(updates);
            dialog.ShowDialog(this);
            return dialog;
        }

        /// <summary>Shows a line when a newer version is out, and nothing when there is none or no answer.</summary>
        private async System.Threading.Tasks.Task MentionUpdateAsync()
        {
            if (!updates.CheckAtStart) return;
            Version latest = await updates.LatestAsync();
            UpdateLabel.Text = $"Version {latest} of the editor is out.";
            UpdateBar.IsVisible = latest > updates.Current;
        }

        /// <summary>
        /// Starts on the command line's choice of game and mods, else on the kept one, else asks for it.
        /// </summary>
        private async void StartSession(string[] args)
        {
            try
            {
                EditorChoice start = EditorChoice.FromArguments(args, out bool complete);
                string map = start.MapPath;
                if (complete)
                {
                    start.GameDir = start.GameDir ?? EditorChoice.FindGame();
                    if (start.GameDir == null) { StatusLabel.Text = "Game install not found; choose it under Game and mods."; return; }
                }
                else start = EditorChoice.Load(settingsFile);
                if (start != null) await StartWithAsync(start, map);
                else await ChooseGameAndModsAsync(map);
            }
            catch (Exception ex) { StatusLabel.Text = "Failed to start: " + ex.Message; HideBusy(); }
        }

        /// <summary>
        /// Loads the game data (many seconds of archive parsing) off the UI thread, so the window paints at once.
        /// </summary>
        private async System.Threading.Tasks.Task StartWithAsync(EditorChoice start, string map = null)
        {
            StatusLabel.Text = "Loading game data…";
            ShowBusy("Loading game data…");
            ModsButton.IsEnabled = NewButton.IsEnabled = OpenButton.IsEnabled = false;
            try
            {
                Release();
                session = await System.Threading.Tasks.Task.Run(() => new EditorSession(start.GameDir, start.GameType, start.Mods));
                choice = start;
                document = new MapDocument(session);
                // Edits fire Changed on the UI thread; background map opens fire it from the loader thread.
                document.Changed += (s, e) =>
                {
                    if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess()) Refresh();
                    else Avalonia.Threading.Dispatcher.UIThread.Post(Refresh);
                };
                StatusLabel.Text = "Game: " + start.GameDir + (start.Mods.Count == 0 ? "" : "; mods: " + string.Join(", ", start.Mods.Select(m => ModDiscovery.Read(m)?.Name ?? Path.GetFileName(m))));
                if (map != null) await OpenInBackground(map);
            }
            finally
            {
                ModsButton.IsEnabled = true;
                NewButton.IsEnabled = OpenButton.IsEnabled = document != null;
                HideBusy();
            }
        }

        /// <summary>Empties the window for another session; its map is gone.</summary>
        private void CloseMap()
        {
            foreach (Window dialog in OwnedWindows.ToList()) dialog.Close();
            DeselectAll();
            MapImage.Source = null;
            BoundsBorder.IsVisible = GhostBorder.IsVisible = false;
            document?.Dispose();
            document = null;
            paletteForPlugin = fittedForPlugin = null;
            SaveButton.IsEnabled = SaveAsButton.IsEnabled = ZoomInButton.IsEnabled = ZoomOutButton.IsEnabled = false;
            TriggersButton.IsEnabled = TeamsButton.IsEnabled = SettingsButton.IsEnabled = EraserButton.IsEnabled = AddMapButton.IsEnabled = false;
            UndoButton.IsEnabled = RedoButton.IsEnabled = HouseCombo.IsEnabled = false;
            TitleLabel.Text = "No map";
            Title = AppName;
        }

        /// <summary>Asks for the game and mods, then starts on them and keeps the choice.</summary>
        private async System.Threading.Tasks.Task ChooseGameAndModsAsync(string map = null)
        {
            if (!await MayDiscardAsync()) return;
            GameAndModsWindow dialog = new GameAndModsWindow(choice);
            await dialog.ShowDialog(this);
            if (dialog.Result == null)
            {
                if (document == null) StatusLabel.Text = "Choose the game and mods to begin.";
                return;
            }
            try
            {
                await StartWithAsync(dialog.Result, map);
                choice.Save(settingsFile);
            }
            catch (Exception ex) { StatusLabel.Text = "Failed to start: " + ex.Message; }
        }

        /// <summary>True when nothing would be lost, or the user agrees to lose it.</summary>
        private async System.Threading.Tasks.Task<bool> MayDiscardAsync()
        {
            if (document == null || !document.HasUnsavedChanges) return true;
            DiscardWindow dialog = new DiscardWindow(document.Title);
            await dialog.ShowDialog(this);
            return dialog.Discard;
        }

        private bool closing;
        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            Release();
        }

        /// <summary>Lets go of the map and of the game data it was drawn with.</summary>
        public void Release()
        {
            CloseMap();
            session?.Dispose();
            session = null;
            frameBitmap?.Dispose();
            frameBitmap = null;
        }

        protected override async void OnClosing(WindowClosingEventArgs e)
        {
            base.OnClosing(e);
            if (closing || document == null || !document.HasUnsavedChanges) return;
            e.Cancel = true;
            if (!await MayDiscardAsync()) return;
            closing = true;
            Close();
        }

        /// <summary>Loads a map off the UI thread; the theater switch alone takes seconds on first use.</summary>
        private async System.Threading.Tasks.Task OpenInBackground(string path)
        {
            StatusLabel.Text = "Opening " + Path.GetFileName(path) + "…";
            ShowBusy("Opening " + Path.GetFileName(path) + "…");
            try
            {
                await System.Threading.Tasks.Task.Run(() => document.Open(path));
                if (document.LoadNotes.Length == 0) StatusLabel.Text = "Opened " + Path.GetFileName(path);
            }
            catch (OtherGameMapException ex)
            {
                bool tiberianDawn = ex.MapGame == MobiusEditor.Model.GameType.TiberianDawn;
                StatusLabel.Text = Path.GetFileName(path) + " is a " + (tiberianDawn ? "Tiberian Dawn" : "Red Alert") + " map. To edit it as one, choose that game under Game and mods.";
                if (tiberianDawn) OpenImportDialog(path);
            }
            catch (Exception ex) { StatusLabel.Text = "Open failed: " + ex.Message; }
            finally { HideBusy(); }
        }

        /// <summary>Offers to convert a Tiberian Dawn map; returned for the headless tests.</summary>
        public ImportWindow OpenImportDialog(string path)
        {
            ImportWindow dialog = new ImportWindow(document, path);
            dialog.Show(this);
            return dialog;
        }

        private async System.Threading.Tasks.Task OpenAsync()
        {
            if (document == null || !await MayDiscardAsync()) return;
            if (await PickMapAsync("Open map") is string path) await OpenInBackground(path);
        }

        private async System.Threading.Tasks.Task AddMapAsync()
        {
            if (document?.IsOpen == true && await PickMapAsync("Add a map to the open one") is string path) OpenAddMapDialog(path);
        }

        /// <summary>Asks where another map goes in the open one; returned for the headless tests.</summary>
        public AddMapWindow OpenAddMapDialog(string path)
        {
            AddMapWindow dialog = new AddMapWindow(document, path);
            dialog.Closed += (s, e) =>
            {
                fittedForPlugin = null;
                Refresh();
            };
            dialog.ShowDialog(this);
            return dialog;
        }

        private async System.Threading.Tasks.Task<string> PickMapAsync(string title)
        {
            IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = false,
                SuggestedStartLocation = await MapsFolderAsync(),
                FileTypeFilter = new[] { new FilePickerFileType("Maps") { Patterns = new[] { "*.mpr", "*.ini", "*.MPR", "*.INI" } } },
            });
            return files.FirstOrDefault()?.TryGetLocalPath();
        }

        /// <summary>The open map's folder, else the one the lobby lists a player's own maps from.</summary>
        private async System.Threading.Tasks.Task<IStorageFolder> MapsFolderAsync()
        {
            string folder = document?.Path != null ? Path.GetDirectoryName(Path.GetFullPath(document.Path)) : EditorChoice.CustomMapsFolder(session.GameType);
            return folder != null && Directory.Exists(folder) ? await StorageProvider.TryGetFolderFromPathAsync(folder) : null;
        }

        private async System.Threading.Tasks.Task SaveAsync()
        {
            if (document == null || !document.IsOpen) return;
            if (document.Path == null) await SaveAsAsync();
            else SaveTo(document.Path);
        }

        private async System.Threading.Tasks.Task SaveAsAsync()
        {
            if (document == null || !document.IsOpen) return;
            bool lobbyMap = session.GameType == MobiusEditor.Model.GameType.RedAlert && !document.Map.BasicSection.SoloMission;
            // The game makes this folder only with the player's first map of its own.
            if (document.Path == null && lobbyMap && EditorChoice.CustomMapsFolder(session.GameType) is string maps) Directory.CreateDirectory(maps);
            string extension = document.Path != null ? Path.GetExtension(document.Path).TrimStart('.') : lobbyMap ? "mpr" : "ini";
            string name = document.Path != null ? Path.GetFileName(document.Path) : string.Concat(document.Title.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c == ':' ? '-' : c)) + "." + extension;
            IStorageFile file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save map as",
                SuggestedFileName = name,
                DefaultExtension = extension,
                SuggestedStartLocation = await MapsFolderAsync(),
            });
            string path = file?.TryGetLocalPath();
            if (path != null) SaveTo(path);
        }

        private void SaveTo(string path)
        {
            try
            {
                document.Save(path);
                StatusLabel.Text = "Saved " + path + (document.Warnings is string warnings ? Environment.NewLine + warnings : "");
            }
            catch (Exception ex) { StatusLabel.Text = "Save failed: " + ex.Message; }
        }

        /// <summary>The object the properties panel is editing; set by a brushless click on the canvas.</summary>
        public object SelectedObject => selectedObject;

        /// <summary>Repopulates the properties panel from the selected object, or hides it.</summary>
        private void RefreshProperties()
        {
            if (selectedObject == null || document == null || !document.IsOpen || !document.IsObjectOnMap(selectedObject))
            {
                selectedObject = null;
                PropertiesPanel.IsVisible = false;
                return;
            }
            MobiusEditor.Shell.ObjectPropertiesPresentation p = MobiusEditor.Shell.ObjectPropertiesPresenter.For(document.Plugin, selectedObject);
            updatingProperties = true;
            try
            {
                PropertiesPanel.IsVisible = true;
                PropTitle.Text = p.Title;
                propertyTypes = p.Types;
                PropTypeRow.IsVisible = p.Types != null;
                PropType.ItemsSource = p.Types?.Labels;
                PropType.SelectedIndex = p.Types?.IndexOf((selectedObject as MobiusEditor.Interface.ITechno)?.TechnoType) ?? -1;
                propertyHouses = p.Houses;
                PropHouse.ItemsSource = p.Houses.Labels;
                PropHouse.SelectedIndex = p.Houses.IndexOf(p.House);
                PropHouse.IsEnabled = p.HouseEnabled;
                PropStrength.Value = p.Strength;
                PropStrength.IsEnabled = p.StrengthEnabled;
                PropDirectionRow.IsVisible = p.DirectionVisible;
                PropDirection.ItemsSource = p.Directions.ToList();
                PropDirection.SelectedItem = p.Direction;
                PropDirection.IsEnabled = p.DirectionEnabled;
                PropMissionRow.IsVisible = p.MissionVisible;
                PropMission.ItemsSource = p.Missions.ToList();
                PropMission.SelectedItem = p.Mission;
                PropTrigger.ItemsSource = p.Triggers.ToList();
                PropTrigger.SelectedItem = p.Triggers.FirstOrDefault(t => t.Equals(p.Trigger ?? "None", StringComparison.OrdinalIgnoreCase)) ?? "None";
                PropTrigger.IsEnabled = p.TriggerEnabled;
                PropBuildingRow.IsVisible = p.BuildingExtrasVisible;
                PropBasePriority.Value = p.BasePriority;
                PropPrebuilt.IsChecked = p.IsPrebuilt;
                PropPrebuilt.IsEnabled = p.PrebuiltEnabled;
                PropSellable.IsVisible = PropRebuild.IsVisible = p.SellableRebuildVisible;
                PropSellable.IsChecked = p.Sellable;
                PropSellable.IsEnabled = p.IsPrebuilt;
                PropRebuild.IsChecked = p.Rebuild;
            }
            finally
            {
                updatingProperties = false;
            }
        }

        /// <summary>Applies one property change as one undo step, then re-presents (enabled states shift).</summary>
        private void ApplyProperty(Action<object> apply)
        {
            if (updatingProperties || selectedObject == null) return;
            object target = selectedObject;
            document.EditObjectProperties(target, () => apply(target));
            RefreshProperties();
        }

        private void WireProperties()
        {
            PropType.SelectionChanged += (s, e) =>
            {
                if (updatingProperties || !(selectedObject is MobiusEditor.Interface.ITechno techno)
                    || !(propertyTypes?.At(PropType.SelectedIndex) is MobiusEditor.Interface.ITechnoType type)) return;
                document.ChangeType(techno, type);
                RefreshProperties();
            };
            PropHouse.SelectionChanged += (s, e) =>
            {
                if (updatingProperties || !(propertyHouses?.At(PropHouse.SelectedIndex) is MobiusEditor.Model.HouseType house)) return;
                ApplyProperty(o =>
                {
                    switch (o)
                    {
                        case MobiusEditor.Model.Building b: b.House = house; break;
                        case MobiusEditor.Model.Unit u: u.House = house; break;
                        case MobiusEditor.Model.Infantry i: i.House = house; break;
                    }
                });
            };
            PropStrength.ValueChanged += (s, e) =>
            {
                if (updatingProperties) return;
                int strength = (int)(PropStrength.Value ?? 256);
                ApplyProperty(o =>
                {
                    switch (o)
                    {
                        case MobiusEditor.Model.Building b: b.Strength = strength; break;
                        case MobiusEditor.Model.Unit u: u.Strength = strength; break;
                        case MobiusEditor.Model.Infantry i: i.Strength = strength; break;
                    }
                });
            };
            PropDirection.SelectionChanged += (s, e) =>
            {
                if (updatingProperties || !(PropDirection.SelectedItem is string directionName)) return;
                ApplyProperty(o =>
                {
                    switch (o)
                    {
                        case MobiusEditor.Model.Building b:
                            b.Direction = document.Map.BuildingDirectionTypes.FirstOrDefault(d => d.Name == directionName) ?? b.Direction;
                            break;
                        case MobiusEditor.Model.Unit u:
                            u.Direction = document.Map.UnitDirectionTypes.FirstOrDefault(d => d.Name == directionName) ?? u.Direction;
                            break;
                        case MobiusEditor.Model.Infantry i:
                            i.Direction = document.Map.UnitDirectionTypes.FirstOrDefault(d => d.Name == directionName) ?? i.Direction;
                            break;
                    }
                });
            };
            PropMission.SelectionChanged += (s, e) =>
            {
                if (updatingProperties || !(PropMission.SelectedItem is string mission)) return;
                ApplyProperty(o =>
                {
                    switch (o)
                    {
                        case MobiusEditor.Model.Unit u: u.Mission = mission; break;
                        case MobiusEditor.Model.Infantry i: i.Mission = mission; break;
                    }
                });
            };
            PropTrigger.SelectionChanged += (s, e) =>
            {
                if (updatingProperties || !(PropTrigger.SelectedItem is string trigger)) return;
                ApplyProperty(o =>
                {
                    switch (o)
                    {
                        case MobiusEditor.Model.Building b: b.Trigger = trigger; break;
                        case MobiusEditor.Model.Unit u: u.Trigger = trigger; break;
                        case MobiusEditor.Model.Infantry i: i.Trigger = trigger; break;
                        case MobiusEditor.Model.Terrain t: t.Trigger = trigger; break;
                    }
                });
            };
            PropBasePriority.ValueChanged += (s, e) =>
            {
                if (updatingProperties) return;
                int priority = (int)(PropBasePriority.Value ?? -1);
                ApplyProperty(o => { if (o is MobiusEditor.Model.Building b) b.BasePriority = priority; });
            };
            PropPrebuilt.IsCheckedChanged += (s, e) =>
            {
                if (updatingProperties) return;
                bool prebuilt = PropPrebuilt.IsChecked == true;
                ApplyProperty(o => { if (o is MobiusEditor.Model.Building b) b.IsPrebuilt = prebuilt; });
            };
            PropSellable.IsCheckedChanged += (s, e) =>
            {
                if (updatingProperties) return;
                bool sellable = PropSellable.IsChecked == true;
                ApplyProperty(o => { if (o is MobiusEditor.Model.Building b) b.Sellable = sellable; });
            };
            PropRebuild.IsCheckedChanged += (s, e) =>
            {
                if (updatingProperties) return;
                bool rebuild = PropRebuild.IsChecked == true;
                ApplyProperty(o => { if (o is MobiusEditor.Model.Building b) b.Rebuild = rebuild; });
            };
        }

        /// <summary>Opens the map settings dialog; returned for the headless tests.</summary>
        public MapSettingsWindow OpenSettingsDialog()
        {
            if (document == null || !document.IsOpen) return null;
            MapSettingsWindow dialog = new MapSettingsWindow(document);
            dialog.Show(this);
            return dialog;
        }

        /// <summary>Opens the new-map theater picker; returned for the headless tests.</summary>
        public NewMapWindow OpenNewMapDialog()
        {
            if (document == null) return null;
            NewMapWindow dialog = new NewMapWindow(document);
            dialog.Show(this);
            return dialog;
        }

        /// <summary>Opens the trigger dialog over the document's edit session; returned for the headless tests.</summary>
        public TriggersWindow OpenTriggersDialog()
        {
            if (document == null || !document.IsOpen) return null;
            TriggersWindow dialog = new TriggersWindow(document);
            dialog.Show(this);
            return dialog;
        }

        /// <summary>Opens the teamtype dialog over the document's edit session; returned for the headless tests.</summary>
        public TeamTypesWindow OpenTeamsDialog()
        {
            if (document == null || !document.IsOpen) return null;
            TeamTypesWindow dialog = new TeamTypesWindow(document);
            dialog.Show(this);
            return dialog;
        }

        /// <summary>Zooms about the viewport center instead of the map corner.</summary>
        private void Zoom(double factor)
        {
            if (document == null || !document.IsOpen) return;
            double fx = MapPanel.Width > 0 ? (Scroller.Offset.X + Scroller.Viewport.Width / 2) / MapPanel.Width : 0.5;
            double fy = MapPanel.Height > 0 ? (Scroller.Offset.Y + Scroller.Viewport.Height / 2) / MapPanel.Height : 0.5;
            document.Scale *= factor;
            Refresh();
            double nx = fx * MapPanel.Width - Scroller.Viewport.Width / 2;
            double ny = fy * MapPanel.Height - Scroller.Viewport.Height / 2;
            // The scroll extent follows the panel size on the next layout pass; set the offset after it.
            Avalonia.Threading.Dispatcher.UIThread.Post(
                () => Scroller.Offset = new Vector(Math.Max(0, nx), Math.Max(0, ny)),
                Avalonia.Threading.DispatcherPriority.Loaded);
        }

        /// <summary>The busy overlay: an indeterminate spinner over the map area during long loads.</summary>
        public void ShowBusy(string text)
        {
            BusyLabel.Text = text;
            BusyOverlay.IsVisible = true;
        }

        public void HideBusy()
        {
            BusyOverlay.IsVisible = false;
        }

        /// <summary>The wheel zooms — viewport rendering made zoom a screenful, so no lag spikes.</summary>
        private void OnWheel(object sender, PointerWheelEventArgs e)
        {
            Zoom(e.Delta.Y > 0 ? 2.0 : 0.5);
            e.Handled = true;
        }

        private MobiusEditor.Model.TemplateType SelectedTemplate => (TemplatePalette.SelectedItem as PaletteEntry)?.Type as MobiusEditor.Model.TemplateType;
        private MobiusEditor.Model.OverlayType SelectedOverlay => (OverlayPalette.SelectedItem as PaletteEntry)?.Type as MobiusEditor.Model.OverlayType;
        private string SelectedCellTrigger => CellTriggerPalette.SelectedItem as string;
        // The row's leading number, not the list index — the search filter can hide rows.
        private int SelectedWaypoint =>
            WaypointPalette.SelectedItem is string row && int.TryParse(row.Split(':')[0], out int index) ? index : -1;
        private MobiusEditor.Model.TerrainType SelectedTerrain => (TerrainPalette.SelectedItem as PaletteEntry)?.Type as MobiusEditor.Model.TerrainType;
        private MobiusEditor.Model.BuildingType SelectedBuilding => (BuildingPalette.SelectedItem as PaletteEntry)?.Type as MobiusEditor.Model.BuildingType;
        private MobiusEditor.Model.UnitType SelectedUnit => (UnitPalette.SelectedItem as PaletteEntry)?.Type as MobiusEditor.Model.UnitType;
        private MobiusEditor.Model.InfantryType SelectedInfantry => (InfantryPalette.SelectedItem as PaletteEntry)?.Type as MobiusEditor.Model.InfantryType;
        private MobiusEditor.Model.SmudgeType SelectedSmudge => (SmudgePalette.SelectedItem as PaletteEntry)?.Type as MobiusEditor.Model.SmudgeType;

        /// <summary>The active brush's palette entry, whichever palette holds it.</summary>
        private PaletteEntry ActiveEntry() =>
            (TemplatePalette.SelectedItem ?? TerrainPalette.SelectedItem ?? OverlayPalette.SelectedItem
             ?? BuildingPalette.SelectedItem ?? UnitPalette.SelectedItem ?? InfantryPalette.SelectedItem
             ?? SmudgePalette.SelectedItem) as PaletteEntry;

        /// <summary>
        /// The placement ghost: a live preview render of the selected type (semi-transparent,
        /// remapped to the toolbar house), footprint-sized, snapped to the hovered cell — so
        /// it is clear what is being placed and where before clicking. Templates fall back to
        /// their pixel-exact thumbnails; the cell-trigger and waypoint brushes show the plain
        /// highlight box.
        /// </summary>
        private void UpdateGhost(System.Drawing.Point? cell)
        {
            PaletteEntry entry = ActiveEntry();
            bool eraser = EraserOn;
            bool boxOnly = eraser || entry == null && (SelectedCellTrigger != null || SelectedWaypoint >= 0);
            if (document == null || !document.IsOpen || cell == null || (entry == null && !boxOnly))
            {
                GhostBorder.IsVisible = false;
                return;
            }
            System.Drawing.Size tile = document.TileSize;
            System.Drawing.Size brush = entry != null && (!eraser || SelectedTemplate != null) ? entry.Item.FootprintCells : new System.Drawing.Size(1, 1);
            System.Drawing.Rectangle box = (eraser ? document.EraseBoundsAt(cell.Value) : null) ?? new System.Drawing.Rectangle(cell.Value, brush);
            GhostBorder.Margin = new Thickness(box.X * tile.Width, box.Y * tile.Height, 0, 0);
            GhostBorder.Width = box.Width * tile.Width;
            GhostBorder.Height = box.Height * tile.Height;
            Avalonia.Media.Imaging.Bitmap live = eraser || entry == null ? null : GhostPreviewFor(entry);
            GhostImage.Source = eraser ? null : (live ?? entry?.Image);
            // The live render already carries the preview alpha; only the thumbnail fallback dims.
            GhostImage.Opacity = live != null ? 1.0 : 0.6;
            GhostImage.Stretch = live != null ? Avalonia.Media.Stretch.None : Avalonia.Media.Stretch.Fill;
            GhostBorder.BorderBrush = eraser ? EraseBorderBrush : PlaceBorderBrush;
            GhostBorder.Background = eraser ? EraseFillBrush : PlaceFillBrush;
            GhostBorder.IsVisible = true;
        }

        private object ghostPreviewType;
        private string ghostPreviewHouse;
        private double ghostPreviewScale;
        private Avalonia.Media.Imaging.Bitmap ghostPreview;

        /// <summary>One preview is cached — the brush, house and zoom change far less often than the pointer moves.</summary>
        private Avalonia.Media.Imaging.Bitmap GhostPreviewFor(PaletteEntry entry)
        {
            string house = document.PlacementHouse?.Name;
            if (!ReferenceEquals(ghostPreviewType, entry.Item.Type) || ghostPreviewHouse != house || ghostPreviewScale != document.Scale)
            {
                using (System.Drawing.Bitmap rendered = document.RenderBrushPreview(entry.Item.Type))
                {
                    ghostPreview = rendered == null ? null : PaletteEntry.ToAvalonia(rendered);
                }
                ghostPreviewType = entry.Item.Type;
                ghostPreviewHouse = house;
                ghostPreviewScale = document.Scale;
            }
            return ghostPreview;
        }

        private static readonly Avalonia.Media.IBrush PlaceBorderBrush = Avalonia.Media.Brush.Parse("#DDFFDD00");
        private static readonly Avalonia.Media.IBrush PlaceFillBrush = Avalonia.Media.Brush.Parse("#18FFDD00");
        private static readonly Avalonia.Media.IBrush EraseBorderBrush = Avalonia.Media.Brush.Parse("#DDFF4444");
        private static readonly Avalonia.Media.IBrush EraseFillBrush = Avalonia.Media.Brush.Parse("#20FF4444");

        private bool EraserOn => EraserButton.IsChecked == true;

        /// <summary>Palette rows grouped by faction/resource category with header rows between groups.</summary>
        private static List<object> GroupedEntries<T>(IReadOnlyList<T> types)
        {
            List<object> list = new List<object>();
            var entries = types.Cast<object>().Select(t => new PaletteEntry(MobiusEditor.Shell.PaletteItem.From(t))).ToList();
            foreach (var group in entries
                .GroupBy(e => MobiusEditor.Shell.PaletteGrouping.GroupOf(e.Type))
                .OrderBy(g => MobiusEditor.Shell.PaletteGrouping.OrderOf(g.Key)))
            {
                if (!string.IsNullOrEmpty(group.Key)) list.Add(new PaletteHeader(group.Key));
                list.AddRange(group);
            }
            return list;
        }

        /// <summary>Every palette's unfiltered rows; the search box narrows what the ListBox shows.</summary>
        private readonly Dictionary<ListBox, List<object>> paletteAllRows = new Dictionary<ListBox, List<object>>();

        private void SetPaletteRows(ListBox palette, IEnumerable<object> rows)
        {
            paletteAllRows[palette] = rows.ToList();
            ApplyPaletteFilter(palette);
        }

        /// <summary>
        /// Shows the rows matching the search box, keeping the selected brush when it
        /// survives the filter; group headers stay only while they still have entries.
        /// </summary>
        private void ApplyPaletteFilter(ListBox palette)
        {
            if (!paletteAllRows.TryGetValue(palette, out List<object> rows)) return;
            string query = PaletteSearch.Text;
            object selected = palette.SelectedItem;
            List<object> filtered = MobiusEditor.Shell.PaletteFilter.Apply(
                rows,
                r => r is PaletteHeader,
                r => r is PaletteEntry entry
                    ? MobiusEditor.Shell.PaletteFilter.Matches(entry.Item, query)
                    : MobiusEditor.Shell.PaletteFilter.Matches(r as string, query));
            palette.ItemsSource = filtered;
            if (selected != null && filtered.Contains(selected)) palette.SelectedItem = selected;
        }

        private void ApplyPaletteFilters()
        {
            foreach (ListBox palette in paletteAllRows.Keys.ToList()) ApplyPaletteFilter(palette);
        }

        /// <summary>Group headers are not brushes; selecting one bounces the selection off.</summary>
        private bool GuardHeader(ListBox palette)
        {
            if (palette.SelectedItem is PaletteHeader)
            {
                palette.SelectedItem = null;
                return true;
            }
            return false;
        }

        private void ClearOtherBrushes(ListBox active)
        {
            foreach (ListBox palette in new[] { TemplatePalette, TerrainPalette, OverlayPalette, BuildingPalette, UnitPalette, InfantryPalette, SmudgePalette, CellTriggerPalette, WaypointPalette })
            {
                if (!ReferenceEquals(palette, active)) palette.SelectedItem = null;
            }
            if (active != null) EraserButton.IsChecked = false;
        }

        /// <summary>Right click: back to a neutral cursor — no brush, no eraser, no selection.</summary>
        private void DeselectAll()
        {
            ClearOtherBrushes(null);
            EraserButton.IsChecked = false;
            selectedObject = null;
            dragObject = null;
            GhostBorder.IsVisible = false;
            RefreshProperties();
        }

        /// <summary>The cell-trigger and waypoint brushes show their indicator layers while active.</summary>
        private void UpdateIndicatorLayers()
        {
            if (document == null || !document.IsOpen) return;
            MobiusEditor.Model.MapLayerFlag layers = MobiusEditor.Model.MapLayerFlag.GameView;
            if (SelectedCellTrigger != null) layers |= MobiusEditor.Model.MapLayerFlag.CellTriggers;
            if (SelectedWaypoint >= 0) layers |= MobiusEditor.Model.MapLayerFlag.WaypointsIndic;
            if (document.Layers != layers)
            {
                document.Layers = layers;
                Refresh();
            }
        }

        private System.Drawing.Point? CellUnder(PointerEventArgs e)
        {
            Point p = e.GetPosition(MapPanel);
            return document.CellAt((int)p.X, (int)p.Y);
        }

        private System.Drawing.Point? SubPixelUnder(PointerEventArgs e)
        {
            Point p = e.GetPosition(MapPanel);
            return document.SubPixelAt((int)p.X, (int)p.Y);
        }

        private void OnPointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (document == null || !document.IsOpen) return;
            // The keys pan the map again after typing in the search box or picking from a list.
            MapPanel.Focus();
            PointerPointProperties props = e.GetCurrentPoint(MapImage).Properties;
            if (props.IsRightButtonPressed)
            {
                DeselectAll();
                e.Handled = true;
                return;
            }
            System.Drawing.Point? cell = CellUnder(e);
            if (cell == null) return;
            if (props.IsLeftButtonPressed && !EraserOn
                && SelectedTemplate == null && SelectedOverlay == null && SelectedCellTrigger == null && SelectedWaypoint < 0
                && SelectedTerrain == null && SelectedUnit == null && SelectedInfantry == null && SelectedBuilding == null && SelectedSmudge == null)
            {
                // No brush: a left click selects the object under the cell for the properties
                // panel, and holding it starts a drag-move released on the target cell.
                selectedObject = document.ObjectAt(cell.Value, SubPixelUnder(e));
                dragObject = selectedObject;
                dragStartCell = cell;
                RefreshProperties();
                return;
            }
            pointerSubPixel = SubPixelUnder(e);
            if (props.IsLeftButtonPressed)
            {
                if (EraserOn)
                {
                    erasing = true;
                    document.BeginStroke();
                    EraseAt(cell.Value);
                    UpdateGhost(cell);
                    return;
                }
                painting = true;
                document.BeginStroke();
                Paint(cell.Value);
            }
        }

        private void OnPointerReleased(object sender, PointerReleasedEventArgs e)
        {
            if (dragObject != null)
            {
                System.Drawing.Point? cell = CellUnder(e);
                if (cell != null && cell != dragStartCell)
                {
                    if (!document.MoveObject(dragObject, cell.Value, SubPixelUnder(e)))
                    {
                        StatusLabel.Text = "Can't move there.";
                    }
                    RefreshProperties();
                }
                dragObject = null;
                dragStartCell = null;
                return;
            }
            if (!painting && !erasing) return;
            painting = erasing = false;
            lastPaintCell = null;
            document.EndStroke();
        }

        private void OnPointerMoved(object sender, PointerEventArgs e)
        {
            if (document == null || !document.IsOpen) return;
            System.Drawing.Point? cell = CellUnder(e);
            if (cell != null && cell != lastPaintCell && SelectedWaypoint < 0)
            {
                pointerSubPixel = SubPixelUnder(e);
                foreach (System.Drawing.Point passed in CellsTo(cell.Value))
                {
                    if (painting) Paint(passed);
                    else if (erasing) EraseAt(passed);
                }
            }
            // A stroke that leaves the map goes on where it comes back, with nothing drawn between.
            if (cell == null) lastPaintCell = null;
            UpdateGhost(cell);
            StatusLabel.Text = cell == null ? "" : document.Describe(cell.Value);
        }

        /// <summary>The cells in a straight line from the stroke's last one to this, which the pointer may have jumped to.</summary>
        private IEnumerable<System.Drawing.Point> CellsTo(System.Drawing.Point cell)
        {
            System.Drawing.Point from = lastPaintCell ?? cell;
            int steps = Math.Max(1, Math.Max(Math.Abs(cell.X - from.X), Math.Abs(cell.Y - from.Y)));
            return Enumerable.Range(1, steps).Select(i => new System.Drawing.Point(
                from.X + (int)Math.Round((cell.X - from.X) * i / (double)steps), from.Y + (int)Math.Round((cell.Y - from.Y) * i / (double)steps))).ToList();
        }

        private void Paint(System.Drawing.Point cell)
        {
            if (SelectedOverlay != null) document.PlaceOverlay(cell, SelectedOverlay);
            else if (SelectedTerrain != null) document.PlaceTerrain(cell, SelectedTerrain);
            else if (SelectedBuilding != null) document.PlaceBuilding(cell, SelectedBuilding);
            else if (SelectedUnit != null) document.PlaceUnit(cell, SelectedUnit);
            else if (SelectedInfantry != null) document.PlaceInfantry(cell, SelectedInfantry, pointerSubPixel);
            else if (SelectedSmudge != null) document.PlaceSmudge(cell, SelectedSmudge);
            else if (SelectedCellTrigger != null) document.PlaceCellTrigger(cell, SelectedCellTrigger);
            else if (SelectedWaypoint >= 0) document.PlaceWaypoint(SelectedWaypoint, cell);
            else document.PlaceTemplate(cell, SelectedTemplate);
            lastPaintCell = cell;
        }

        /// <summary>
        /// The eraser removes the top thing on the cell. Cell triggers and waypoints go first while their
        /// tab is open, and the ground only under a ground brush.
        /// </summary>
        private void EraseAt(System.Drawing.Point cell)
        {
            bool erased = SelectedCellTrigger != null || ToolTabs.SelectedIndex == 7 ? document.EraseCellTrigger(cell)
                : (SelectedWaypoint >= 0 || ToolTabs.SelectedIndex == 8) && document.EraseWaypointAt(cell);
            if (!erased && !document.EraseTopAt(cell, pointerSubPixel) && SelectedTemplate != null) document.EraseTemplate(cell, SelectedTemplate);
            lastPaintCell = cell;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (document != null && e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                if (e.Key == Key.Z && e.KeyModifiers.HasFlag(KeyModifiers.Shift)) { document.Redo(); e.Handled = true; return; }
                if (e.Key == Key.Z) { document.Undo(); e.Handled = true; return; }
                if (e.Key == Key.Y) { document.Redo(); e.Handled = true; return; }
                if (e.Key == Key.S) { _ = SaveAsync(); e.Handled = true; return; }
            }
            // WASD and arrow keys pan the map — unless the user is typing or browsing a list.
            if (document != null && document.IsOpen && e.KeyModifiers == KeyModifiers.None && !FocusIsInInputControl())
            {
                double step = Math.Max(document.TileSize.Width * 2, Scroller.Viewport.Width / 8);
                double dx = 0, dy = 0;
                switch (e.Key)
                {
                    case Key.W: case Key.Up: dy = -step; break;
                    case Key.S: case Key.Down: dy = step; break;
                    case Key.A: case Key.Left: dx = -step; break;
                    case Key.D: case Key.Right: dx = step; break;
                }
                if (dx != 0 || dy != 0)
                {
                    Scroller.Offset = new Vector(Math.Max(0, Scroller.Offset.X + dx), Math.Max(0, Scroller.Offset.Y + dy));
                    e.Handled = true;
                    return;
                }
            }
            if (e.Key == Key.Delete && e.KeyModifiers == KeyModifiers.None && document != null && document.IsOpen
                && selectedObject != null && !(FocusManager?.GetFocusedElement() is TextBox))
            {
                document.EraseObject(selectedObject);
                dragObject = null;
                RefreshProperties();
                e.Handled = true;
                return;
            }
            base.OnKeyDown(e);
        }

        private bool FocusIsInInputControl()
        {
            object focused = FocusManager?.GetFocusedElement();
            return focused is TextBox || focused is NumericUpDown || focused is ListBox || focused is ListBoxItem || focused is ComboBox;
        }

        /// <summary>
        /// A freshly opened map starts with its playable area fitted to the viewport and scrolled
        /// into view. Returns false while the viewport is not laid out yet (a retry is queued),
        /// so the first expensive render never happens at the wrong scale.
        /// </summary>
        private bool FitToViewport()
        {
            if (ReferenceEquals(fittedForPlugin, document.Plugin)) return true;
            double vw = Scroller.Bounds.Width, vh = Scroller.Bounds.Height;
            if (vw < 50 || vh < 50)
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(Refresh, Avalonia.Threading.DispatcherPriority.Background);
                return false;
            }
            fittedForPlugin = document.Plugin;
            System.Drawing.Rectangle bounds = document.Map.Bounds;
            double mapW = (bounds.Width + 2) * 128.0, mapH = (bounds.Height + 2) * 128.0;
            double[] steps = { 1, 0.5, 0.25, 0.125, 1.0 / 16, 1.0 / 32 };
            double fit = steps.FirstOrDefault(s => mapW * s <= vw && mapH * s <= vh);
            if (fit == 0) fit = 1.0 / 32;
            if (document.Scale > fit) document.Scale = fit;
            double cell = document.TileSize.Width;
            Avalonia.Threading.Dispatcher.UIThread.Post(
                () => Scroller.Offset = new Vector(Math.Max(0, (bounds.X - 1) * cell), Math.Max(0, (bounds.Y - 1) * cell)),
                Avalonia.Threading.DispatcherPriority.Loaded);
            return true;
        }

        private void Refresh()
        {
            if (document == null || !document.IsOpen) return;
            if (!FitToViewport()) return;
            TitleLabel.Text = document.Title;
            Title = document.Title + " — " + AppName;
            ZoomLabel.Text = (document.Scale * 100).ToString("0.#") + "%";
            SaveButton.IsEnabled = SaveAsButton.IsEnabled = ZoomInButton.IsEnabled = ZoomOutButton.IsEnabled = true;
            TriggersButton.IsEnabled = TeamsButton.IsEnabled = SettingsButton.IsEnabled = EraserButton.IsEnabled = true;
            AddMapButton.IsEnabled = session.GameType == MobiusEditor.Model.GameType.RedAlert;
            UndoButton.IsEnabled = document.CanUndo;
            RedoButton.IsEnabled = document.CanRedo;
            // Rebuild the palettes only when a different map is open, or per-op refreshes would drop the selection.
            if (!ReferenceEquals(paletteForPlugin, document.Plugin))
            {
                SetPaletteRows(TemplatePalette, document.AvailableTemplates().Select(t => new PaletteEntry(MobiusEditor.Shell.PaletteItem.From(t))));
                SetPaletteRows(TerrainPalette, GroupedEntries(document.AvailableTerrain()));
                SetPaletteRows(OverlayPalette, GroupedEntries(document.AvailableOverlays()));
                SetPaletteRows(BuildingPalette, GroupedEntries(document.AvailableBuildings()));
                SetPaletteRows(UnitPalette, GroupedEntries(document.AvailableUnits()));
                SetPaletteRows(InfantryPalette, GroupedEntries(document.AvailableInfantry()));
                SetPaletteRows(SmudgePalette, document.AvailableSmudge().Select(t => new PaletteEntry(MobiusEditor.Shell.PaletteItem.From(t))));
                placementHouses = new MobiusEditor.Shell.HousePicker(document.Map.HouseTypes);
                HouseCombo.ItemsSource = placementHouses.Labels;
                HouseCombo.SelectedIndex = 0;
                HouseCombo.IsEnabled = true;
                paletteForPlugin = document.Plugin;
            }
            // A map's kind decides what its first waypoints are called.
            List<string> waypoints = document.Map.Waypoints.Select((w, i) => i + ": " + w.Name).ToList();
            if (!paletteAllRows.TryGetValue(WaypointPalette, out List<object> knownWaypoints) || !knownWaypoints.OfType<string>().SequenceEqual(waypoints))
            {
                int selected = SelectedWaypoint;
                SetPaletteRows(WaypointPalette, waypoints);
                if (selected >= 0 && selected < waypoints.Count) WaypointPalette.SelectedItem = waypoints[selected];
            }
            // The eligible cell triggers follow the trigger list; rebuild only when it actually changed.
            List<string> cellTriggers = document.AvailableCellTriggers().ToList();
            bool triggersUnchanged = paletteAllRows.TryGetValue(CellTriggerPalette, out List<object> knownTriggers)
                && knownTriggers.OfType<string>().SequenceEqual(cellTriggers);
            if (!triggersUnchanged)
            {
                string selected = SelectedCellTrigger;
                SetPaletteRows(CellTriggerPalette, cellTriggers);
                if (selected != null) CellTriggerPalette.SelectedItem = cellTriggers.FirstOrDefault(n => n.Equals(selected, StringComparison.OrdinalIgnoreCase));
            }
            PresentFrame();
            // Zoom or map changes leave the ghost's position stale; it returns on the next pointer move.
            GhostBorder.IsVisible = false;
            // Undo can retire the selected object; drop the panel when it does.
            if (selectedObject != null && !document.IsObjectOnMap(selectedObject)) RefreshProperties();
            if (document.LoadNotes.Length > 0) StatusLabel.Text = document.LoadNotes.Length + " load note(s): " + document.LoadNotes[0];
        }

        /// <summary>Above this many pixels the whole-map surface would risk gigabyte bitmaps (a 128-cell map at 100% is 16384², 1 GB — the Deck crash), so the viewport path takes over.</summary>
        private const long FullSurfacePixelBudget = 4096L * 4096;
        private bool viewportMode;
        private System.Drawing.Rectangle viewportBlock;

        /// <summary>
        /// Presents the map: at modest zooms the cached whole-map surface with dirty-region
        /// copies; past the surface budget, only the block of cells around the viewport is
        /// rendered and positioned inside the full-size panel, so zooming to 100% costs a
        /// screenful, not gigabytes.
        /// </summary>
        private void PresentFrame()
        {
            System.Drawing.Size tile = document.TileSize;
            double mapPixelWidth = document.Map.Metrics.Width * (double)tile.Width;
            double mapPixelHeight = document.Map.Metrics.Height * (double)tile.Height;
            // The panel carries the full map size so the scrollbars are right in both modes.
            MapPanel.Width = mapPixelWidth;
            MapPanel.Height = mapPixelHeight;
            // The playable bounds: the map's edge is NOT the boundary — the game plays inside this rectangle.
            System.Drawing.Rectangle bounds = document.Map.Bounds;
            BoundsBorder.Margin = new Thickness(bounds.X * tile.Width - 2, bounds.Y * tile.Height - 2, 0, 0);
            BoundsBorder.Width = bounds.Width * tile.Width + 4;
            BoundsBorder.Height = bounds.Height * tile.Height + 4;
            BoundsBorder.IsVisible = true;
            if ((long)mapPixelWidth * (long)mapPixelHeight <= FullSurfacePixelBudget)
            {
                if (viewportMode)
                {
                    viewportMode = false;
                    viewportBlock = System.Drawing.Rectangle.Empty;
                    MapImage.Margin = new Thickness(0);
                }
                PresentFull();
            }
            else
            {
                viewportMode = true;
                PresentViewport();
            }
        }

        private void PresentFull()
        {
            System.Drawing.Bitmap cache = document.UpdateRenderCache(out System.Drawing.Rectangle dirty);
            if (EnsureFrame(cache.Width, cache.Height))
            {
                dirty = new System.Drawing.Rectangle(0, 0, cache.Width, cache.Height);
            }
            if (dirty.Width <= 0 || dirty.Height <= 0)
            {
                return;
            }
            CopyToFrame(cache, dirty, dirty);
            MapImage.InvalidateVisual();
        }

        /// <summary>The block of cells the viewport needs, with a margin so small scrolls stay free.</summary>
        private System.Drawing.Rectangle NeededCells(int margin)
        {
            System.Drawing.Size tile = document.TileSize;
            int x0 = (int)(Scroller.Offset.X / tile.Width) - margin;
            int y0 = (int)(Scroller.Offset.Y / tile.Height) - margin;
            int x1 = (int)((Scroller.Offset.X + Scroller.Viewport.Width) / tile.Width) + margin + 1;
            int y1 = (int)((Scroller.Offset.Y + Scroller.Viewport.Height) / tile.Height) + margin + 1;
            System.Drawing.Rectangle cells = System.Drawing.Rectangle.FromLTRB(x0, y0, x1, y1);
            cells.Intersect(new System.Drawing.Rectangle(0, 0, document.Map.Metrics.Width, document.Map.Metrics.Height));
            return cells;
        }

        private void PresentViewport()
        {
            viewportBlock = NeededCells(3);
            RenderViewportBlock();
        }

        /// <summary>On scroll, re-render only when the viewport leaves the current block.</summary>
        private void PresentViewportIfMoved()
        {
            System.Drawing.Rectangle needed = NeededCells(1);
            if (!viewportBlock.Contains(needed))
            {
                viewportBlock = NeededCells(3);
                RenderViewportBlock();
            }
        }

        private void RenderViewportBlock()
        {
            if (viewportBlock.Width <= 0 || viewportBlock.Height <= 0) return;
            System.Drawing.Size tile = document.TileSize;
            using (System.Drawing.Bitmap block = document.RenderBlock(viewportBlock))
            {
                EnsureFrame(block.Width, block.Height);
                System.Drawing.Rectangle all = new System.Drawing.Rectangle(0, 0, block.Width, block.Height);
                CopyToFrame(block, all, all);
            }
            MapImage.Margin = new Thickness(viewportBlock.X * tile.Width, viewportBlock.Y * tile.Height, 0, 0);
            MapImage.InvalidateVisual();
        }

        /// <summary>Reuses the frame bitmap, recreating on size change; true when recreated.</summary>
        private bool EnsureFrame(int width, int height)
        {
            if (frameBitmap != null && frameBitmap.PixelSize.Width == width && frameBitmap.PixelSize.Height == height)
            {
                return false;
            }
            WriteableBitmap old = frameBitmap;
            frameBitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormats.Bgra8888, AlphaFormat.Unpremul);
            MapImage.Source = frameBitmap;
            old?.Dispose();
            return true;
        }

        private void CopyToFrame(System.Drawing.Bitmap source, System.Drawing.Rectangle srcRect, System.Drawing.Rectangle dstRect)
        {
            BitmapData data = source.LockBits(new System.Drawing.Rectangle(0, 0, source.Width, source.Height), ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                using (ILockedFramebuffer fb = frameBitmap.Lock())
                {
                    int rowBytes = srcRect.Width * 4;
                    byte[] row = new byte[rowBytes];
                    for (int y = 0; y < srcRect.Height; y++)
                    {
                        Marshal.Copy(data.Scan0 + (srcRect.Y + y) * data.Stride + srcRect.X * 4, row, 0, rowBytes);
                        Marshal.Copy(row, 0, fb.Address + (dstRect.Y + y) * fb.RowBytes + dstRect.X * 4, rowBytes);
                    }
                }
            }
            finally { source.UnlockBits(data); }
            if (!ReferenceEquals(MapImage.Source, frameBitmap)) MapImage.Source = frameBitmap;
        }
    }
}
