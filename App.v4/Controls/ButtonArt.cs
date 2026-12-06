using SharpDX.XInput;
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using x360ce.Engine;

namespace x360ce.App.Controls
{
	/// <summary>
	/// The pictures of the Buttons page as vector art: for each button of the controller, the shapes of its picture as outlines in
	/// a square cell, and the arrow beside it.
	/// </summary>
	/// <remarks>
	/// scripts/art/build_controller_vector writes the outlines and their colours into ButtonArt.Generated.cs from the CorelDRAW
	/// art in scripts/art/buttons. This part holds the types the generated part fills, builds each outline's path once, shared
	/// by every row and never disposed, and draws them: at rest in the art's colours for the theme, and pressed with the face
	/// in the theme's green (<see cref="PadControlImager.LightColor"/>, as the lit marks of the General page) and the letter or
	/// symbol dark.
	/// </remarks>
	internal static partial class ButtonArt
	{

		#region Types the generated part fills

		/// <summary>What a shape is in a picture, which says how a press changes its colour.</summary>
		public enum PieceRole
		{
			/// <summary>The edge round the button: it keeps its colour.</summary>
			Body,
			/// <summary>The button's colour: green when pressed.</summary>
			Face,
			/// <summary>The letter or symbol on the face: dark when pressed.</summary>
			Symbol,
			/// <summary>The arrow beside the button.</summary>
			Arrow,
		}

		/// <summary>One shape of a picture: its role, its colours at rest in each theme, and its outline, built once.</summary>
		public sealed class Piece
		{
			public Piece(PieceRole role, FillMode mode, Color light, Color dark, float[] points, byte[] types)
			{
				Role = role;
				_Light = light;
				_Dark = dark;
				var outline = new PointF[points.Length / 2];
				for (var i = 0; i < outline.Length; i++)
					outline[i] = new PointF(points[i * 2], points[i * 2 + 1]);
				Path = new GraphicsPath(outline, types, mode);
			}

			public readonly PieceRole Role;

			/// <summary>The outline in millimetres in the cell, shared and never to be disposed.</summary>
			public readonly GraphicsPath Path;

			readonly Color _Light, _Dark;

			/// <summary>The colour the shape is filled with.</summary>
			/// <param name="dark">The dark theme is in use.</param>
			/// <param name="on">The button is pressed.</param>
			public Color ColorFor(bool dark, bool on)
			{
				if (on && Role == PieceRole.Face)
					return PadControlImager.LightColor(NavImageType.Active);
				if (on && Role == PieceRole.Symbol)
					return SymbolOnColor;
				return dark ? _Dark : _Light;
			}
		}

		/// <summary>One button's picture: the button, and its shapes back to front.</summary>
		sealed class Picture
		{
			public Picture(GamepadButtonFlags button, Piece[] pieces)
			{
				Button = button;
				Pieces = pieces;
			}

			public readonly GamepadButtonFlags Button;
			public readonly Piece[] Pieces;
		}

		#endregion

		/// <summary>A button's shapes back to front, shared and never to be disposed, or null when the art has none for it.</summary>
		public static Piece[] GetPieces(GamepadButtonFlags button)
		{
			foreach (var picture in Pictures)
				if (picture.Button == button)
					return picture.Pieces;
			return null;
		}

		/// <summary>The arrow's shapes, shared and never to be disposed.</summary>
		public static Piece[] GetArrowPieces()
		{
			return ArrowPieces;
		}

		/// <summary>The square a picture is drawn in inside a box: as large as fits, in the middle, a twenty-fourth of the box inside its edges so the outline's last anti-aliased pixels are not cut off.</summary>
		public static RectangleF Fit(RectangleF box)
		{
			var margin = Math.Max(1f, Math.Min(box.Width, box.Height) / 24f);
			box = RectangleF.Inflate(box, -margin, -margin);
			var side = Math.Min(box.Width, box.Height);
			return new RectangleF(box.X + (box.Width - side) / 2, box.Y + (box.Height - side) / 2, side, side);
		}

		/// <summary>Draws a button's picture as large as fits a box, anti-aliased from the shared outlines.</summary>
		/// <param name="g">Where to draw; its state is kept.</param>
		/// <param name="box">The box the picture is centred in, in the graphics' units.</param>
		/// <param name="button">The button to draw.</param>
		/// <param name="dark">The dark theme is in use.</param>
		/// <param name="on">The button is pressed.</param>
		/// <param name="page">The colour behind the picture, which a picture shown greyed out fades into.</param>
		/// <param name="enabled">False to draw the picture greyed out.</param>
		public static void Draw(Graphics g, RectangleF box, GamepadButtonFlags button, bool dark, bool on, Color page, bool enabled)
		{
			var pieces = GetPieces(button);
			if (pieces != null)
				DrawPieces(g, box, pieces, dark, on, page, enabled);
		}

		/// <summary>Draws the arrow beside a button as large as fits a box.</summary>
		public static void DrawArrow(Graphics g, RectangleF box, bool dark)
		{
			DrawPieces(g, box, ArrowPieces, dark, false, Color.Empty, true);
		}

		static void DrawPieces(Graphics g, RectangleF box, Piece[] pieces, bool dark, bool on, Color page, bool enabled)
		{
			var saved = g.Save();
			try
			{
				var square = Fit(box);
				g.SmoothingMode = SmoothingMode.AntiAlias;
				g.TranslateTransform(square.X, square.Y);
				g.ScaleTransform(square.Width / CellSide, square.Height / CellSide);
				foreach (var piece in pieces)
				{
					var color = piece.ColorFor(dark, on);
					using (var brush = new SolidBrush(enabled ? color : Faded(color, page)))
						g.FillPath(brush, piece.Path);
				}
			}
			finally
			{
				g.Restore(saved);
			}
		}

		/// <summary>
		/// A colour as it looks greyed out on the page: mixed into the page's colour as far as <see cref="EngineHelper.DisabledOpacity"/>
		/// leaves it. Opaque, so shapes drawn over each other do not show through.
		/// </summary>
		public static Color Faded(Color color, Color page)
		{
			var opacity = EngineHelper.DisabledOpacity;
			return Color.FromArgb(
				(int)Math.Round(page.R + (color.R - page.R) * opacity),
				(int)Math.Round(page.G + (color.G - page.G) * opacity),
				(int)Math.Round(page.B + (color.B - page.B) * opacity));
		}

	}
}
