using JocysCom.ClassLibrary.Controls.UiTree;
using JocysCom.ClassLibrary.Controls;
using JocysCom.ClassLibrary.Controls.Themes;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using x360ce.App.UiTree;
using x360ce.Engine;

namespace x360ce.App.Controls
{
	/// <summary>
	/// The controller picture with its marks.
	/// </summary>
	/// <remarks>
	/// Everything is drawn onto one surface rather than composed from child controls. The body, the marks, their letters
	/// and icons and the axis dots are vector art (<see cref="ControllerArt"/>), each mark named by the <see cref="MapCode"/>
	/// the mapping list (<see cref="ImageInfos"/>) also names it by, so the picture and the list cannot drift apart.
	/// </remarks>
	public class XboxImageUserControl : UserControl
	{

		/// <summary>The picture's width in pixels at 100 %; it grows with the screen's scale.</summary>
		public const int DisplayWidth = 256;

		// Opacities: a shown mark, opaque as the art is, and a recording mark on the dark half of its blink, which stays
		// faintly visible so the target does not vanish.
		const float ShownOpacity = 1f;
		const float RecordIdleOpacity = 0.2f;

		/// <summary>How far round its marks a group still shows them to the pointer, in millimetres of the art.</summary>
		public const float HoverMargin = 151f;

		/// <summary>
		/// How far from a mark's middle a click still lands on it, in millimetres: 18 pixels at 100 %, where a D-pad mark is
		/// only 71 mm across, 8 pixels. It takes in the whole of the largest mark, and where two marks' circles meet, the
		/// nearer middle wins.
		/// </summary>
		public const float HitRadius = 150f;

		/// <summary>How far a thumbstick's dot travels from its rest each way, in millimetres: its edge reaches the inner rim of the stick's cap.</summary>
		public const float ThumbTravel = 106f;

		/// <summary>How far a trigger's dot rises from its rest when the trigger is fully pressed, in millimetres: to the top of the trigger's slot.</summary>
		public const float TriggerTravel = 164f;

		public XboxImageUserControl()
		{
			SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint
				| ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
			Size = new Size(DisplayWidth, (int)Math.Round(DisplayWidth * ControllerArt.CanvasHeight / ControllerArt.CanvasWidth));
			BackColor = SystemColors.Control;
			_Designing = ControlsHelper.IsDesignMode(this);
		}

		/// <summary>True in a forms designer, which has no art to draw.</summary>
		readonly bool _Designing;

		PadControlImager _Imager;
		ImageInfos _Infos;
		MapTo _MappedTo;
		bool _Enabled = true;

		readonly Dictionary<MapCode, MarkState> _States = new Dictionary<MapCode, MarkState>();
		readonly Dictionary<string, RectangleF> _Groups = new Dictionary<string, RectangleF>();

		struct MarkState
		{
			public NavImageType Type;
			public bool Show;
		}

		/// <summary>Raised to begin recording the mapping the user clicked.</summary>
		public Action<SettingsMapItem> StartRecording;

		/// <summary>Raised to end recording; returns true when something was captured.</summary>
		public Func<bool> StopRecording;

		#region Setup

		public void InitializeImages(ImageInfos imageInfos, PadControlImager imager, MapTo mappedTo)
		{
			_Infos = imageInfos;
			_Imager = imager;
			_MappedTo = mappedTo;
			_States.Clear();
			foreach (var info in imageInfos)
				_States[info.Code] = new MarkState { Type = NavImageType.Normal, Show = false };
			BuildGroups();
			Invalidate();
		}

		/// <summary>
		/// Work out the area each hover group covers, in millimetres, from the marks that belong to it.
		/// </summary>
		/// <remarks>
		/// Derived rather than written down, so a mark moved in the art moves the area that reveals it.
		/// </remarks>
		void BuildGroups()
		{
			_Groups.Clear();
			AddGroup(nameof(SettingsConverter.LeftThumbCodes), SettingsConverter.LeftThumbCodes);
			AddGroup(nameof(SettingsConverter.RightThumbCodes), SettingsConverter.RightThumbCodes);
			AddGroup(nameof(SettingsConverter.DPadCodes), SettingsConverter.DPadCodes);
			AddGroup(nameof(SettingsConverter.MainButtonCodes), SettingsConverter.MainButtonCodes);
			AddGroup(nameof(SettingsConverter.MenuButtonCodes), SettingsConverter.MenuButtonCodes);
			AddGroup(nameof(SettingsConverter.TriggerButtonCodes), SettingsConverter.TriggerButtonCodes);
			AddGroup(nameof(SettingsConverter.ShoulderButtonCodes), SettingsConverter.ShoulderButtonCodes);
		}

		/// <summary>
		/// A group's area: each of its marks with <see cref="HoverMargin"/> round it, and for a trigger the whole travel of
		/// its dot, so the pointer anywhere on a trigger shows the trigger marks.
		/// </summary>
		void AddGroup(string name, List<MapCode> codes)
		{
			RectangleF? area = null;
			foreach (var info in _Infos.Where(x => codes.Contains(x.Code)))
			{
				var bounds = ControllerArt.MarkBounds(ControllerArt.GetNameCode(info.Code));
				if (bounds.IsEmpty)
					continue;
				bounds.Inflate(HoverMargin, HoverMargin);
				area = area.HasValue ? RectangleF.Union(area.Value, bounds) : bounds;
				PointF rest;
				float radius;
				if ((info.Code == MapCode.LeftTrigger || info.Code == MapCode.RightTrigger) && ControllerArt.TryGetAxisDot(info.Code, out rest, out radius))
				{
					var top = TriggerDotPoint(rest, 1f);
					area = RectangleF.Union(area.Value, RectangleF.FromLTRB(rest.X - radius, top.Y - radius, rest.X + radius, rest.Y + radius));
				}
			}
			if (area.HasValue)
				_Groups[name] = area.Value;
		}

		#endregion

		#region State the pad sets

		/// <summary>Show or hide a mapping's mark, in the given state.</summary>
		public void SetImage(MapCode code, NavImageType type, bool show)
		{
			code = ControllerArt.GetNameCode(code);
			var target = _States.ContainsKey(code) ? _States[code] : new MarkState();
			// Nothing to repaint when neither the colour nor the visibility moved.
			if (target.Type == type && target.Show == show)
				return;
			_States[code] = new MarkState { Type = type, Show = show };
			Invalidate();
		}

		/// <summary>Fades the controller while the emulated controller is not connected.</summary>
		/// <remarks>It is faded while the picture is disabled too, as the boxes beside it are when no device is mapped.</remarks>
		public void SetEnabled(bool enabled)
		{
			if (_Enabled == enabled)
				return;
			_Enabled = enabled;
			Invalidate();
		}

		/// <summary>Thumbstick position, each axis from -1 (left, down) to 1 (right, up).</summary>
		public void SetThumbPosition(bool isLeft, float x, float y)
		{
			var value = new PointF(Clamp(x), Clamp(y));
			// Called on every state update, for a stick that mostly rests.
			if (value == (isLeft ? _LeftThumb : _RightThumb))
				return;
			if (isLeft)
				_LeftThumb = value;
			else
				_RightThumb = value;
			Invalidate();
		}

		/// <summary>Trigger travel, from 0 (released) to 1 (fully pressed).</summary>
		public void SetTriggerLevel(bool isLeft, float level)
		{
			level = level < 0f ? 0f : level > 1f ? 1f : level;
			if (level == (isLeft ? _LeftTrigger : _RightTrigger))
				return;
			if (isLeft)
				_LeftTrigger = level;
			else
				_RightTrigger = level;
			Invalidate();
		}

		static float Clamp(float value)
		{
			return value < -1f ? -1f : value > 1f ? 1f : value;
		}

		PointF _LeftThumb, _RightThumb;
		float _LeftTrigger, _RightTrigger;

		#endregion

		#region Help text

		/// <summary>Show a short instruction under the controller; it clears itself.</summary>
		public void SetHelpText(string text = null, bool mappingDone = false)
		{
			_HelpText = text ?? "";
			_MappingDone = mappingDone;
			Invalidate();
			if (!_MappingDone && string.IsNullOrEmpty(_HelpText))
				return;
			ControlsHelper.BeginInvoke(() =>
			{
				_HelpText = "";
				_MappingDone = false;
				Invalidate();
			}, 4000);
		}

		string _HelpText = "";
		bool _MappingDone;

		#endregion

		#region Painting

		/// <summary>The picture's width at the screen's scale, and no height of its own.</summary>
		/// <remarks>
		/// On the General page the picture has a column of its own between the two columns of boxes and names, which take
		/// the width their words need in every language, and it is drawn to fit the height the rows make, in the middle of
		/// the room it is given, so it never pushes the boxes apart or lies under a name.
		/// </remarks>
		public override Size GetPreferredSize(Size proposedSize)
		{
			return new Size((int)Math.Round(DisplayWidth * ControlsHelper.DpiScale), 0);
		}

		/// <summary>
		/// Where the body is drawn: the largest rectangle of the art's shape that fits the control, centred across, at the
		/// top, in whole pixels.
		/// </summary>
		internal Rectangle BodyBounds
		{
			get
			{
				var scale = Math.Max(0.0001f, Math.Min(Width / ControllerArt.CanvasWidth, Height / ControllerArt.CanvasHeight));
				var width = Math.Max(1, (int)Math.Round(ControllerArt.CanvasWidth * scale));
				var height = Math.Max(1, (int)Math.Round(ControllerArt.CanvasHeight * scale));
				return new Rectangle((Width - width) / 2, 0, width, height);
			}
		}

		/// <summary>Makes the art's millimetres the control's pixels.</summary>
		/// <remarks>
		/// Taken from the body's rectangle, which is rounded to whole pixels, so a mark lands on the pixels the body under it
		/// is drawn on.
		/// </remarks>
		static void ToControl(Graphics g, Rectangle body)
		{
			g.TranslateTransform(body.X, body.Y);
			g.ScaleTransform(body.Width / ControllerArt.CanvasWidth, body.Height / ControllerArt.CanvasHeight);
		}

		/// <summary>A pixel of the control in the art's millimetres: the pixel's middle, where it is drawn with <see cref="PixelOffsetMode.Half"/>.</summary>
		PointF ToCanvas(Point location)
		{
			var body = BodyBounds;
			return new PointF((location.X + 0.5f - body.X) * ControllerArt.CanvasWidth / body.Width,
				(location.Y + 0.5f - body.Y) * ControllerArt.CanvasHeight / body.Height);
		}

		/// <summary>The body as painted, with every letter and icon on it, kept at the size and in the theme it was made for.</summary>
		Bitmap _Body;

		/// <summary>True when <see cref="_Body"/> is the dark theme's.</summary>
		bool _BodyDark;

		/// <summary>The body kept, for tests: one, of the size last painted.</summary>
		internal Bitmap CachedBody { get { return _Body; } }

		/// <summary>
		/// The body at the size it fills, in the theme given: the one kept, or a new one in its place when the size or the
		/// theme changed. The letters and icons are drawn on it in their colours on a bare cap.
		/// </summary>
		/// <remarks>
		/// Each letter or icon lies on its mark, in its own colour (<see cref="ControllerArt.RestSymbolColor"/>), so it shows
		/// on its dark cap. Drawn here, it costs nothing to paint, and the picture switched off is the whole picture faded,
		/// letters and all; a lit mark draws its letter again over itself in the theme's colour (<see cref="DrawMark"/>).
		/// </remarks>
		Bitmap PaintedBody(Size size, bool dark)
		{
			if (_Body != null && _Body.Size == size && _BodyDark == dark)
				return _Body;
			DisposeBody();
			var body = ControllerArt.RenderBody(dark, size);
			using (var g = Graphics.FromImage(body))
			{
				g.SmoothingMode = SmoothingMode.AntiAlias;
				g.PixelOffsetMode = PixelOffsetMode.Half;
				ToControl(g, new Rectangle(Point.Empty, size));
				foreach (var code in ControllerArt.SymbolCodes)
					using (var brush = new SolidBrush(ControllerArt.RestSymbolColor(code)))
						g.FillPath(brush, ControllerArt.GetSymbol(code));
			}
			_Body = body;
			_BodyDark = dark;
			return body;
		}

		static Color SymbolColor(bool dark)
		{
			return dark ? ControllerArt.SymbolColorDark : ControllerArt.SymbolColorLight;
		}

		void DisposeBody()
		{
			if (_Body != null)
				_Body.Dispose();
			_Body = null;
		}

		protected override void OnPaint(PaintEventArgs e)
		{
			base.OnPaint(e);
			if (_Designing)
				return;
			try
			{
				var bounds = BodyBounds;
				// The theme repaints every window when it changes, so the body follows it here.
				var body = PaintedBody(bounds.Size, FormsTheme.IsDark);
				// Pixel for pixel: the body is already the size it fills.
				e.Graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
				e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
				var shown = _Enabled && Enabled;
				if (shown)
					e.Graphics.DrawImage(body, bounds);
				else
					ControlsHelper.DrawImageWithOpacity(e.Graphics, body, bounds, EngineHelper.DisabledOpacity);
				var saved = e.Graphics.Save();
				e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
				ToControl(e.Graphics, bounds);
				if (_Infos != null)
					foreach (var info in _Infos)
						DrawMark(e.Graphics, info, shown);
				if (shown)
					DrawIndicators(e.Graphics);
				e.Graphics.Restore(saved);

				DrawHelpText(e.Graphics);
			}
			// GDI+ reports a draw it found no memory for as out of memory. Left to escape, it makes Windows Forms draw a
			// red cross here for the rest of the session. This paint is skipped; the next one draws again.
			catch (OutOfMemoryException ex)
			{
				// Once for all four pictures: while memory is short, every paint of every tab fails the same way.
				if (!_PaintFaultWritten)
				{
					_PaintFaultWritten = true;
					JocysCom.ClassLibrary.Runtime.LogHelper.Current.WriteException(ex);
				}
			}
		}

		/// <summary>Whether a paint that ran out of memory has been written to the log: once for every controller picture.</summary>
		static bool _PaintFaultWritten;

		/// <summary>
		/// Fills a mapping's mark in its state's colour, in millimetres, then its letter or icon over it in the theme's colour,
		/// as strongly as the mark is filled: a faint mark leaves the letter nearly its colour on a bare cap.
		/// </summary>
		/// <param name="shown">The picture is switched on; switched off, the letter is faded as the body is.</param>
		void DrawMark(Graphics g, ImageInfo info, bool shown)
		{
			// An axis shares its mark with a direction; only the direction draws it.
			if (ControllerArt.GetNameCode(info.Code) != info.Code)
				return;
			MarkState state;
			if (!_States.TryGetValue(info.Code, out state))
				return;
			var opacity = state.Show
				? ShownOpacity
				: state.Type == NavImageType.Record ? RecordIdleOpacity : 0f;
			var mark = ControllerArt.GetMark(info.Code);
			if (opacity <= 0f || mark == null)
				return;
			using (var brush = new SolidBrush(Color.FromArgb((int)Math.Round(opacity * 255), PadControlImager.LightColor(state.Type))))
				g.FillPath(brush, mark);
			var symbol = ControllerArt.GetSymbol(info.Code);
			if (symbol == null)
				return;
			var alpha = (int)Math.Round(opacity * (shown ? 255 : EngineHelper.DisabledOpacity * 255));
			using (var brush = new SolidBrush(Color.FromArgb(alpha, SymbolColor(_BodyDark))))
				g.FillPath(brush, symbol);
		}

		void DrawIndicators(Graphics g)
		{
			if (_Infos == null)
				return;
			using (var brush = new SolidBrush(ControllerArt.AxisColor))
			{
				DrawThumb(g, brush, MapCode.LeftThumbButton, _LeftThumb);
				DrawThumb(g, brush, MapCode.RightThumbButton, _RightThumb);
				DrawTrigger(g, brush, MapCode.LeftTrigger, _LeftTrigger);
				DrawTrigger(g, brush, MapCode.RightTrigger, _RightTrigger);
			}
		}

		/// <summary>
		/// Where a thumbstick's dot is drawn, in millimetres, each axis of the stick from -1 to 1.
		/// </summary>
		/// <param name="rest">Where the dot rests, the stick centred.</param>
		/// <remarks>Pure, so the travel can be checked without drawing anything.</remarks>
		public static PointF ThumbDotPoint(PointF rest, PointF position)
		{
			// The art's coordinates run down the way, so up on the stick is negative here.
			return new PointF(rest.X + Clamp(position.X) * ThumbTravel, rest.Y - Clamp(position.Y) * ThumbTravel);
		}

		void DrawThumb(Graphics g, Brush brush, MapCode code, PointF position)
		{
			PointF rest;
			float radius;
			if (ControllerArt.TryGetAxisDot(code, out rest, out radius))
				DrawDot(g, brush, ThumbDotPoint(rest, position), radius);
		}

		/// <summary>
		/// Where a trigger's dot is drawn, in millimetres, for a given amount of travel, from 0 released to 1 pressed.
		/// </summary>
		/// <param name="rest">Where the dot rests, the trigger released.</param>
		/// <remarks>Pure, so the travel can be checked without drawing anything.</remarks>
		public static PointF TriggerDotPoint(PointF rest, float level)
		{
			level = level < 0f ? 0f : level > 1f ? 1f : level;
			// Pressing lifts the dot up the trigger's slot.
			return new PointF(rest.X, rest.Y - level * TriggerTravel);
		}

		/// <summary>
		/// Draw a trigger's dot at the height its trigger is pressed to.
		/// </summary>
		/// <remarks>
		/// The dot is always on screen and slides, which is what makes it read as travel. Hiding
		/// it while the trigger is released turns the same thing into a blink.
		/// </remarks>
		void DrawTrigger(Graphics g, Brush brush, MapCode code, float level)
		{
			PointF rest;
			float radius;
			if (ControllerArt.TryGetAxisDot(code, out rest, out radius))
				DrawDot(g, brush, TriggerDotPoint(rest, level), radius);
		}

		static void DrawDot(Graphics g, Brush brush, PointF middle, float radius)
		{
			g.FillEllipse(brush, middle.X - radius, middle.Y - radius, radius * 2, radius * 2);
		}

		void DrawHelpText(Graphics g)
		{
			if (!_MappingDone && string.IsNullOrEmpty(_HelpText))
				return;
			// An instruction is a notice, and the end of the mapping a success.
			var key = _MappingDone ? "ForegroundSuccess" : "ForegroundInformation";
			var text = _MappingDone ? UiLanguage.T("XboxImageUserControl.MappingDone", "Mapping Done") : _HelpText;
			using (var brush = new SolidBrush(JocysCom.ClassLibrary.Controls.Themes.FormsTheme.GetColor(key)))
			using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Far })
				g.DrawString(text, Font, brush, new RectangleF(0, 0, Width, Height), format);
		}

		#endregion

		#region Pointer

		protected override void OnMouseMove(MouseEventArgs e)
		{
			base.OnMouseMove(e);
			if (_Imager == null || ControlsHelper.IsDesignMode(this))
				return;
			var point = ToCanvas(e.Location);
			var before = HoverSignature();
			_Imager.ShowLeftThumbButtons = InGroup(nameof(SettingsConverter.LeftThumbCodes), point);
			_Imager.ShowRightThumbButtons = InGroup(nameof(SettingsConverter.RightThumbCodes), point);
			_Imager.ShowDPadButtons = InGroup(nameof(SettingsConverter.DPadCodes), point);
			_Imager.ShowMainButtons = InGroup(nameof(SettingsConverter.MainButtonCodes), point);
			_Imager.ShowMenuButtons = InGroup(nameof(SettingsConverter.MenuButtonCodes), point);
			_Imager.ShowTriggerButtons = InGroup(nameof(SettingsConverter.TriggerButtonCodes), point);
			_Imager.ShowShoulderButtons = InGroup(nameof(SettingsConverter.ShoulderButtonCodes), point);
			// The mark a click records is the one the pointer is on, and it lights its box.
			_Pointed = _Infos == null ? null : HitTest(e.Location);
			_Imager.PointedMark = _Pointed == null ? (MapCode?)null : ControllerArt.GetNameCode(_Pointed.Code);
			if (HoverSignature() != before)
				_Imager.UpdateLights();
			ShowPointedHelp();
		}

		/// <summary>The mapping a click records, the pointer being on its mark, or null.</summary>
		ImageInfo _Pointed;

		/// <summary>The mapping the info bar speaks of, or null while it shows the picture's own help.</summary>
		ImageInfo _HelpShown;

		/// <summary>Whether the mapping the info bar speaks of was being recorded when it was written.</summary>
		bool _HelpRecording;

		/// <summary>
		/// Says in the info bar what a click does where the pointer is: record the mapping under it, or stop recording it,
		/// with what the mapping's box is for. Off the marks the picture's own help comes back. The pointer is a hand
		/// wherever a click records.
		/// </summary>
		/// <remarks>
		/// Called on each move of the pointer and each update of the lights, so it follows a recording that ends by itself;
		/// it writes only when what it says changes.
		/// </remarks>
		internal void ShowPointedHelp()
		{
			var info = _Pointed;
			var recorder = _Imager == null ? null : _Imager.Recorder;
			var recording = info != null && recorder != null && recorder.Recording
				&& recorder.CurrentMap != null && recorder.CurrentMap.Code == info.Code;
			if (info == _HelpShown && recording == _HelpRecording)
				return;
			_HelpShown = info;
			_HelpRecording = recording;
			Cursor = info == null ? Cursors.Default : Cursors.Hand;
			if (info == null)
			{
				UiHelp.ShowOwn(this);
				return;
			}
			var box = info.Control;
			UiHelp.ShowPart(this,
				recording
					? UiLanguage.T("XboxImageUserControl.ClickToStop", "Click to stop recording")
					: UiLanguage.T("XboxImageUserControl.ClickToRecord", "Click to record"),
				box == null ? null : UiLanguage.HelpOf(box, "AccessibleDescription", box.AccessibleDescription));
		}

		string HoverSignature()
		{
			if (_Imager == null)
				return "";
			return string.Concat(
				_Imager.ShowLeftThumbButtons, _Imager.ShowRightThumbButtons, _Imager.ShowDPadButtons,
				_Imager.ShowMainButtons, _Imager.ShowMenuButtons, _Imager.ShowTriggerButtons,
				_Imager.ShowShoulderButtons, _Imager.PointedMark);
		}

		bool InGroup(string name, PointF canvasPoint)
		{
			RectangleF bounds;
			return _Groups.TryGetValue(name, out bounds) && bounds.Contains(canvasPoint);
		}

		protected override void OnMouseLeave(EventArgs e)
		{
			base.OnMouseLeave(e);
			// The info bar has gone back to what it said before the pointer came, as it does for every control.
			_Pointed = null;
			_HelpShown = null;
			_HelpRecording = false;
			Cursor = Cursors.Default;
			if (_Imager == null)
				return;
			_Imager.ShowLeftThumbButtons = false;
			_Imager.ShowRightThumbButtons = false;
			_Imager.ShowDPadButtons = false;
			_Imager.ShowMainButtons = false;
			_Imager.ShowMenuButtons = false;
			_Imager.ShowTriggerButtons = false;
			_Imager.ShowShoulderButtons = false;
			_Imager.PointedMark = null;
			_Imager.UpdateLights();
		}

		protected override void OnMouseDown(MouseEventArgs e)
		{
			base.OnMouseDown(e);
			if (e.Button != MouseButtons.Left || _Infos == null || _Imager == null)
				return;
			var info = HitTest(e.Location);
			if (info == null)
				return;
			var map = SettingsManager.Current.SettingsMap
				.FirstOrDefault(x => x.MapTo == _MappedTo && x.Code == info.Code);
			if (map == null)
				return;
			var record = true;
			// Clicking the mapping already being recorded stops rather than restarts it.
			if (_Imager.Recorder.Recording)
			{
				var current = _Imager.Recorder.CurrentMap;
				if (StopRecording != null)
					StopRecording();
				record = map != current;
			}
			if (record && StartRecording != null)
				StartRecording(map);
			ShowPointedHelp();
		}

		/// <summary>Mapping under the pointer, or null.</summary>
		/// <remarks>
		/// A mapping is under the pointer within <see cref="HitRadius"/> of its mark's middle, so a small mark is easy to
		/// click. Where two are, the nearest middle wins, and a tie keeps the first: an axis and its direction share a mark,
		/// and the axis comes first in the list.
		/// </remarks>
		public ImageInfo HitTest(Point location)
		{
			if (_Infos == null)
				return null;
			var point = ToCanvas(location);
			ImageInfo best = null;
			var bestDistance = (double)HitRadius * HitRadius;
			foreach (var info in _Infos)
			{
				var code = ControllerArt.GetNameCode(info.Code);
				if (ControllerArt.GetMark(code) == null)
					continue;
				var middle = ControllerArt.MarkCentre(code);
				var dx = point.X - middle.X;
				var dy = point.Y - middle.Y;
				var distance = (double)dx * dx + (double)dy * dy;
				// Within the radius, and nearer than any before: a tie keeps the first.
				if (best == null ? distance > bestDistance : distance >= bestDistance)
					continue;
				bestDistance = distance;
				best = info;
			}
			return best;
		}

		#endregion

		protected override void Dispose(bool disposing)
		{
			if (disposing)
				DisposeBody();
			base.Dispose(disposing);
		}

	}
}
