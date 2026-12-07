namespace x360ce.App.Controls
{
	partial class BaseFormWithHeader
	{
		/// <summary>
		/// Required designer variable.
		/// </summary>
		private System.ComponentModel.IContainer components = null;

		/// <summary>
		/// Clean up any resources being used.
		/// </summary>
		/// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
		protected override void Dispose(bool disposing)
		{
			if (disposing && (components != null))
			{
				components.Dispose();
			}
			base.Dispose(disposing);
		}

		#region Windows Form Designer generated code

		/// <summary>
		/// Required method for Designer support - do not modify
		/// the contents of this method with the code editor.
		/// </summary>
		private void InitializeComponent()
		{
			this.TopPanel = new System.Windows.Forms.TableLayoutPanel();
			this.HelpPictureBox = new System.Windows.Forms.PictureBox();
			this.HelpTextTableLayoutPanel = new System.Windows.Forms.TableLayoutPanel();
			this.HelpSubjectLabel = new System.Windows.Forms.Label();
			this.HelpBodyLabel = new System.Windows.Forms.Label();
			this.HeaderPictureBox = new System.Windows.Forms.PictureBox();
			this.BusyLoadingCircle = new MRG.Controls.UI.LoadingCircle();
			this.TopPanel.SuspendLayout();
			((System.ComponentModel.ISupportInitialize)(this.HelpPictureBox)).BeginInit();
			this.HelpTextTableLayoutPanel.SuspendLayout();
			((System.ComponentModel.ISupportInitialize)(this.HeaderPictureBox)).BeginInit();
			this.SuspendLayout();
			//
			// TopPanel
			//
			this.TopPanel.AutoSize = true;
			this.TopPanel.AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowAndShrink;
			this.TopPanel.BackColor = System.Drawing.SystemColors.Info;
			this.TopPanel.ColumnCount = 3;
			this.TopPanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
			this.TopPanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
			this.TopPanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
			this.TopPanel.Controls.Add(this.HelpPictureBox, 0, 0);
			this.TopPanel.Controls.Add(this.HelpTextTableLayoutPanel, 1, 0);
			this.TopPanel.Controls.Add(this.HeaderPictureBox, 2, 0);
			this.TopPanel.Dock = System.Windows.Forms.DockStyle.Top;
			this.TopPanel.Location = new System.Drawing.Point(0, 0);
			this.TopPanel.Margin = new System.Windows.Forms.Padding(0);
			this.TopPanel.Name = "TopPanel";
			this.TopPanel.Padding = new System.Windows.Forms.Padding(8);
			this.TopPanel.RowCount = 1;
			this.TopPanel.RowStyles.Add(new System.Windows.Forms.RowStyle());
			this.TopPanel.Size = new System.Drawing.Size(948, 64);
			this.TopPanel.TabIndex = 22;
			//
			// HelpPictureBox
			//
			this.HelpPictureBox.Anchor = System.Windows.Forms.AnchorStyles.Left;
			this.HelpPictureBox.Image = global::x360ce.App.Properties.Resources.tip_48x48;
			this.HelpPictureBox.Margin = new System.Windows.Forms.Padding(0, 0, 8, 0);
			this.HelpPictureBox.Name = "HelpPictureBox";
			this.HelpPictureBox.Size = new System.Drawing.Size(24, 24);
			this.HelpPictureBox.TabIndex = 8;
			this.HelpPictureBox.TabStop = false;
			//
			// HelpTextTableLayoutPanel
			//
			this.HelpTextTableLayoutPanel.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right)));
			this.HelpTextTableLayoutPanel.AutoSize = true;
			this.HelpTextTableLayoutPanel.AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowAndShrink;
			this.HelpTextTableLayoutPanel.ColumnCount = 1;
			this.HelpTextTableLayoutPanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
			this.HelpTextTableLayoutPanel.Controls.Add(this.HelpSubjectLabel, 0, 0);
			this.HelpTextTableLayoutPanel.Controls.Add(this.HelpBodyLabel, 0, 1);
			this.HelpTextTableLayoutPanel.Margin = new System.Windows.Forms.Padding(0);
			this.HelpTextTableLayoutPanel.Name = "HelpTextTableLayoutPanel";
			this.HelpTextTableLayoutPanel.RowCount = 2;
			this.HelpTextTableLayoutPanel.RowStyles.Add(new System.Windows.Forms.RowStyle());
			this.HelpTextTableLayoutPanel.RowStyles.Add(new System.Windows.Forms.RowStyle());
			this.HelpTextTableLayoutPanel.TabIndex = 0;
			//
			// HelpSubjectLabel
			//
			this.HelpSubjectLabel.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right)));
			this.HelpSubjectLabel.AutoSize = true;
			this.HelpSubjectLabel.FlatStyle = System.Windows.Forms.FlatStyle.System;
			this.HelpSubjectLabel.Font = new System.Drawing.Font("Microsoft Sans Serif", 8.25F, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
			this.HelpSubjectLabel.Margin = new System.Windows.Forms.Padding(0);
			this.HelpSubjectLabel.Name = "HelpSubjectLabel";
			this.HelpSubjectLabel.TabIndex = 5;
			this.HelpSubjectLabel.Text = "Help Subject";
			//
			// HelpBodyLabel
			//
			this.HelpBodyLabel.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right)));
			this.HelpBodyLabel.AutoSize = true;
			this.HelpBodyLabel.Margin = new System.Windows.Forms.Padding(0);
			this.HelpBodyLabel.Name = "HelpBodyLabel";
			this.HelpBodyLabel.TabIndex = 7;
			//
			// HeaderPictureBox
			//
			this.HeaderPictureBox.Anchor = System.Windows.Forms.AnchorStyles.Right;
			this.HeaderPictureBox.Controls.Add(this.BusyLoadingCircle);
			this.HeaderPictureBox.Image = global::x360ce.App.Properties.Resources.app_96x96;
			this.HeaderPictureBox.Margin = new System.Windows.Forms.Padding(8, 0, 0, 0);
			this.HeaderPictureBox.Name = "HeaderPictureBox";
			this.HeaderPictureBox.Size = new System.Drawing.Size(48, 48);
			this.HeaderPictureBox.TabIndex = 6;
			this.HeaderPictureBox.TabStop = false;
			//
			// BusyLoadingCircle
			//
			this.BusyLoadingCircle.Active = false;
			this.BusyLoadingCircle.Color = System.Drawing.Color.SteelBlue;
			this.BusyLoadingCircle.Dock = System.Windows.Forms.DockStyle.Fill;
			this.BusyLoadingCircle.InnerCircleRadius = 8;
			this.BusyLoadingCircle.Name = "BusyLoadingCircle";
			this.BusyLoadingCircle.NumberSpoke = 24;
			this.BusyLoadingCircle.OuterCircleRadius = 9;
			this.BusyLoadingCircle.RotationSpeed = 30;
			this.BusyLoadingCircle.SpokeThickness = 4;
			this.BusyLoadingCircle.StylePreset = MRG.Controls.UI.LoadingCircle.StylePresets.IE7;
			this.BusyLoadingCircle.TabIndex = 9;
			//
			// BaseFormWithHeader
			//
			this.ClientSize = new System.Drawing.Size(948, 525);
			this.Controls.Add(this.TopPanel);
			this.Name = "BaseFormWithHeader";
			this.Text = "BaseForm";
			this.TopPanel.ResumeLayout(false);
			this.TopPanel.PerformLayout();
			((System.ComponentModel.ISupportInitialize)(this.HelpPictureBox)).EndInit();
			this.HelpTextTableLayoutPanel.ResumeLayout(false);
			this.HelpTextTableLayoutPanel.PerformLayout();
			((System.ComponentModel.ISupportInitialize)(this.HeaderPictureBox)).EndInit();
			this.ResumeLayout(false);
			this.PerformLayout();

		}

		#endregion

		internal System.Windows.Forms.TableLayoutPanel TopPanel;
		internal System.Windows.Forms.TableLayoutPanel HelpTextTableLayoutPanel;
		internal MRG.Controls.UI.LoadingCircle BusyLoadingCircle;
		internal System.Windows.Forms.PictureBox HeaderPictureBox;
		internal System.Windows.Forms.Label HelpBodyLabel;
		internal System.Windows.Forms.PictureBox HelpPictureBox;
		internal System.Windows.Forms.Label HelpSubjectLabel;
	}
}
