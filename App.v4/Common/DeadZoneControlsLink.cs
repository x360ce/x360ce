using System;
using System.Windows.Forms;

namespace x360ce.App
{

	/// <summary>
	///  Link 3 controls.
	/// </summary>
	public class DeadZoneControlsLink : IDisposable
	{

		public DeadZoneControlsLink(TrackBar trackBar, NumericUpDown numericUpDown, TextBox textBox, int maxValue)
		{
			// Trackbar will be mapped as main settings control.
			_TrackBar = trackBar;
			_NumericUpDown = numericUpDown;
			_NumericUpDown.Maximum = maxValue;
			// The box beside the slider shows the percent, and takes a percent typed in it.
			SliderValueBox.Attach(_TrackBar, textBox, "{0} %");
			// Update values from TrackBar before events attached.
			UpdateValue();
			_TrackBar.ValueChanged += _TrackBar_ValueChanged;
			_NumericUpDown.ValueChanged += _NumericUpDown_ValueChanged;
		}

		public event EventHandler<EventArgs> ValueChanged;
		TrackBar _TrackBar;
		NumericUpDown _NumericUpDown;
		object eventsLock = new object();

		void _TrackBar_ValueChanged(object sender, EventArgs e)
		{
			UpdateValue();
			var ev = ValueChanged;
			if (ev != null) ev(this, new EventArgs());
		}

		void UpdateValue()
		{
			lock (eventsLock)
			{
				if (IsDisposing) return;
				_NumericUpDown.ValueChanged -= new System.EventHandler(_NumericUpDown_ValueChanged);
				var percent = _TrackBar.Value;
				// Update NumericUpDown.
				var value = (decimal)Math.Round((float)percent / 100f * (float)_NumericUpDown.Maximum);
				if (_NumericUpDown.Value != value) _NumericUpDown.Value = value;
				_NumericUpDown.ValueChanged += new System.EventHandler(_NumericUpDown_ValueChanged);
			}
		}

		void _NumericUpDown_ValueChanged(object sender, EventArgs e)
		{
			EventHandler<EventArgs> ev;
			lock (eventsLock)
			{
				if (IsDisposing) return;
				var control = (NumericUpDown)sender;
				_TrackBar.ValueChanged -= new System.EventHandler(_TrackBar_ValueChanged);
				var percent = (int)Math.Round(((float)control.Value / (float)_NumericUpDown.Maximum) * 100f);
				// Update TrackBar;
				if (_TrackBar.Value != percent) _TrackBar.Value = percent;
				_TrackBar.ValueChanged += new System.EventHandler(_TrackBar_ValueChanged);
				ev = ValueChanged;
			}
			if (ev != null) ev(this, new EventArgs());
		}

		#region IDisposable

		public void Dispose()
		{
			Dispose(true);
			GC.SuppressFinalize(this);
		}

		bool IsDisposing;

		// The bulk of the clean-up code is implemented in Dispose(bool)
		protected virtual void Dispose(bool disposing)
		{
			if (disposing)
			{
				IsDisposing = true;
				// Free managed resources.
				lock (eventsLock)
				{
					_TrackBar.ValueChanged -= _TrackBar_ValueChanged;
					_NumericUpDown.ValueChanged -= _NumericUpDown_ValueChanged;
					_TrackBar = null;
					_NumericUpDown = null;
				}
			}
		}

		#endregion

	}
}
