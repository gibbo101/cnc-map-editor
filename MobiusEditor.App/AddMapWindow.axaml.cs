using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using MobiusEditor.Headless;
using MobiusEditor.Model;
using MobiusEditor.Shell;

namespace MobiusEditor.App
{
    /// <summary>Asks where another map goes in the open one, adds it, then says what was left behind.</summary>
    public partial class AddMapWindow : Window
    {
        private readonly MapDocument document;
        private readonly System.Drawing.Size size;
        private bool working;
        private System.Drawing.Size move;
        private string meeting;

        public AddMapWindow() { InitializeComponent(); }

        public AddMapWindow(MapDocument document, string path) : this()
        {
            this.document = document;
            CancelButton.Click += (s, e) => Close();
            Closing += (s, e) => e.Cancel = working;
            try
            {
                size = MapStitch.PlayableSize(path);
                SidePanel.IsVisible = document.Session.GameOf(path) == GameType.TiberianDawn;
            }
            catch (Exception ex) { Finish("This map can't be added. " + ex.Message); return; }
            MessageLabel.Text = $"{Path.GetFileName(path)} is {size.Width} by {size.Height} cells. Its ground, buildings, units and waypoints go into the open map. "
                + "Its triggers and teams don't, and where the two maps meet you blend the ground by hand.";
            System.Drawing.Size grid = document.Map.Metrics.Size;
            int right = grid.Width - 1 - size.Width, bottom = grid.Height - 1 - size.Height;
            if (right < 1 || bottom < 1) { Finish($"This map can't be added: it is {size.Width} by {size.Height} cells, larger than the open map can be."); return; }
            (XNud.Minimum, XNud.Maximum, YNud.Minimum, YNud.Maximum) = (1, right, 1, bottom);
            XNud.ValueChanged += (s, e) => DescribePlace();
            YNud.ValueChanged += (s, e) => DescribePlace();
            TopLeftButton.Click += (s, e) => MoveTo(1, 1);
            TopRightButton.Click += (s, e) => MoveTo(right, 1);
            BottomLeftButton.Click += (s, e) => MoveTo(1, bottom);
            BottomRightButton.Click += (s, e) => MoveTo(right, bottom);
            System.Drawing.Point place = MapStitch.FindRoom(document.Map, size) ?? new System.Drawing.Point(1, 1);
            MoveTo(place.X, place.Y);
            OkButton.Click += async (s, e) => await AddAsync(path);
            Opened += async (s, e) => await LookForMeetingAsync(path);
        }

        /// <summary>Loads the map once to see whether it fits the open one, and starts where the two meet when they do.</summary>
        private async Task LookForMeetingAsync(string path)
        {
            SetWorking(true);
            PlaceLabel.Text = "Looking for what both maps show…";
            MapStitch.Meeting? found = null;
            string refusal = null;
            try { found = await Task.Run(() => MapStitch.FindMeeting(document.Session, document.Plugin, path)); }
            catch (Exception ex) { refusal = "This map can't be added. " + ex.Message; }
            SetWorking(false);
            if (refusal != null) { Finish(refusal); return; }
            if (!(found is MapStitch.Meeting at)) { DescribePlace(); return; }
            string why = at.Landmark == null ? "Both maps show some of the same ground, and it lies on itself here. " : $"Both maps have one {at.Landmark}, and the two stand on the same place here. ";
            MeetingButton.IsVisible = true;
            MeetingButton.Click += (s, e) => MoveTo(at.Corner.X, at.Corner.Y, at.Move, why);
            MoveTo(at.Corner.X, at.Corner.Y, at.Move, why);
        }

        private void SetWorking(bool on)
        {
            working = on;
            OkButton.IsEnabled = CancelButton.IsEnabled = ChoicePanel.IsEnabled = !on;
            Progress.IsVisible = on;
        }

        private System.Drawing.Point Place => new System.Drawing.Point((int)(XNud.Value ?? 1), (int)(YNud.Value ?? 1));

        private void MoveTo(int x, int y, System.Drawing.Size openMapMoves = default, string reason = null)
        {
            move = openMapMoves;
            XNud.Value = x;
            YNud.Value = y;
            meeting = reason;
            DescribePlace();
            meeting = null;
        }

        private void DescribePlace()
        {
            System.Drawing.Rectangle area = new System.Drawing.Rectangle(Place, size);
            string moves = move.IsEmpty ? "" : MapStitch.Describe(move) + " ";
            PlaceLabel.Text = meeting + moves + $"It covers {area.Left},{area.Top} to {area.Right - 1},{area.Bottom - 1}. " + (MapStitch.IsEmpty(document.Map, new System.Drawing.Rectangle(area.Location - move, area.Size))
                ? "Nothing is there yet." : "Something is there already: the added map takes its place, ground and objects alike.");
        }

        private async Task AddAsync(string path)
        {
            bool nod = NodRadio.IsChecked == true;
            System.Drawing.Point place = Place;
            SetWorking(true);
            string message;
            try
            {
                await Task.Run(() => document.AddMap(path, nod, place, move));
                message = "Added. Undo takes the whole map out again.";
                NotesLabel.Text = string.Join(Environment.NewLine + Environment.NewLine, document.LoadNotes);
                NotesLabel.IsVisible = document.LoadNotes.Length > 0;
            }
            catch (Exception ex) { message = "This map can't be added. " + ex.Message; }
            SetWorking(false);
            Finish(message);
        }

        private void Finish(string message)
        {
            MessageLabel.Text = message;
            Progress.IsVisible = ChoicePanel.IsVisible = OkButton.IsVisible = false;
            CancelButton.Content = "Close";
            CancelButton.IsEnabled = true;
        }
    }
}
