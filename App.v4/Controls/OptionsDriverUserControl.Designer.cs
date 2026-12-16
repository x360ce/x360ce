namespace x360ce.App.Controls
{
	partial class OptionsDriverUserControl
	{
		/// <summary>Required designer variable.</summary>
		private System.ComponentModel.IContainer components = null;

		/// <summary>Clean up any resources being used.</summary>
		/// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
		protected override void Dispose(bool disposing)
		{
			if (disposing && (components != null))
				components.Dispose();
			base.Dispose(disposing);
		}

		#region Component Designer generated code

		/// <summary>Required method for Designer support - do not modify the contents of this method with the code editor.</summary>
		private void InitializeComponent()
		{
			this.DriverGroupBox = new System.Windows.Forms.GroupBox();
			this.DriverLayoutPanel = new System.Windows.Forms.TableLayoutPanel();
			this.DriverLabel = new System.Windows.Forms.Label();
			this.DriverTextBox = new System.Windows.Forms.TextBox();
			this.DriverRefreshButton = new System.Windows.Forms.Button();
			this.DriverInstallButton = new System.Windows.Forms.Button();
			this.DriverUninstallButton = new System.Windows.Forms.Button();
			this.DriverNotePanel = new System.Windows.Forms.FlowLayoutPanel();
			this.DriverNoteLabel = new System.Windows.Forms.Label();
			this.DriverDownloadLabel = new System.Windows.Forms.Label();
			this.DriverLinkLabel = new System.Windows.Forms.LinkLabel();
			this.DriverGroupBox.SuspendLayout();
			this.DriverLayoutPanel.SuspendLayout();
			this.DriverNotePanel.SuspendLayout();
			this.SuspendLayout();
			//
			// DriverGroupBox
			//
			this.DriverGroupBox.AutoSize = true;
			this.DriverGroupBox.AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowAndShrink;
			this.DriverGroupBox.Controls.Add(this.DriverLayoutPanel);
			this.DriverGroupBox.Dock = System.Windows.Forms.DockStyle.Top;
			this.DriverGroupBox.Name = "DriverGroupBox";
			this.DriverGroupBox.TabIndex = 0;
			this.DriverGroupBox.TabStop = false;
			//
			// DriverLayoutPanel
			//
			this.DriverLayoutPanel.AutoSize = true;
			this.DriverLayoutPanel.AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowAndShrink;
			this.DriverLayoutPanel.ColumnCount = 5;
			this.DriverLayoutPanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
			this.DriverLayoutPanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
			this.DriverLayoutPanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
			this.DriverLayoutPanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
			this.DriverLayoutPanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
			this.DriverLayoutPanel.Controls.Add(this.DriverLabel, 0, 0);
			this.DriverLayoutPanel.Controls.Add(this.DriverTextBox, 1, 0);
			this.DriverLayoutPanel.Controls.Add(this.DriverRefreshButton, 2, 0);
			this.DriverLayoutPanel.Controls.Add(this.DriverInstallButton, 3, 0);
			this.DriverLayoutPanel.Controls.Add(this.DriverUninstallButton, 4, 0);
			this.DriverLayoutPanel.Controls.Add(this.DriverNotePanel, 1, 1);
			this.DriverLayoutPanel.Dock = System.Windows.Forms.DockStyle.Top;
			this.DriverLayoutPanel.Name = "DriverLayoutPanel";
			this.DriverLayoutPanel.RowCount = 2;
			this.DriverLayoutPanel.RowStyles.Add(new System.Windows.Forms.RowStyle());
			this.DriverLayoutPanel.RowStyles.Add(new System.Windows.Forms.RowStyle());
			this.DriverLayoutPanel.SetColumnSpan(this.DriverNotePanel, 4);
			this.DriverLayoutPanel.TabIndex = 0;
			//
			// DriverLabel
			//
			this.DriverLabel.Anchor = System.Windows.Forms.AnchorStyles.Left;
			this.DriverLabel.AutoSize = true;
			this.DriverLabel.Margin = new System.Windows.Forms.Padding(8, 8, 0, 0);
			this.DriverLabel.Name = "DriverLabel";
			this.DriverLabel.TabIndex = 0;
			this.DriverLabel.Text = "Driver";
			//
			// DriverTextBox
			//
			this.DriverTextBox.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right)));
			this.DriverTextBox.BackColor = System.Drawing.SystemColors.Control;
			this.DriverTextBox.Margin = new System.Windows.Forms.Padding(8, 8, 0, 0);
			this.DriverTextBox.Name = "DriverTextBox";
			this.DriverTextBox.ReadOnly = true;
			this.DriverTextBox.TabIndex = 1;
			this.DriverTextBox.TabStop = false;
			//
			// DriverRefreshButton
			//
			this.DriverRefreshButton.Anchor = System.Windows.Forms.AnchorStyles.Left;
			this.DriverRefreshButton.AutoSize = true;
			this.DriverRefreshButton.AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowAndShrink;
			this.DriverRefreshButton.Margin = new System.Windows.Forms.Padding(8, 8, 0, 0);
			this.DriverRefreshButton.Name = "DriverRefreshButton";
			this.DriverRefreshButton.TabIndex = 2;
			this.DriverRefreshButton.Text = "Refresh";
			this.DriverRefreshButton.UseVisualStyleBackColor = true;
			this.DriverRefreshButton.Click += new System.EventHandler(this.DriverRefreshButton_Click);
			//
			// DriverInstallButton
			//
			this.DriverInstallButton.Anchor = System.Windows.Forms.AnchorStyles.Left;
			this.DriverInstallButton.AutoSize = true;
			this.DriverInstallButton.AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowAndShrink;
			this.DriverInstallButton.Enabled = false;
			this.DriverInstallButton.Margin = new System.Windows.Forms.Padding(8, 8, 0, 0);
			this.DriverInstallButton.Name = "DriverInstallButton";
			this.DriverInstallButton.TabIndex = 3;
			this.DriverInstallButton.Text = "Install";
			this.DriverInstallButton.UseVisualStyleBackColor = true;
			this.DriverInstallButton.Click += new System.EventHandler(this.DriverInstallButton_Click);
			//
			// DriverUninstallButton
			//
			this.DriverUninstallButton.Anchor = System.Windows.Forms.AnchorStyles.Left;
			this.DriverUninstallButton.AutoSize = true;
			this.DriverUninstallButton.AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowAndShrink;
			this.DriverUninstallButton.Enabled = false;
			this.DriverUninstallButton.Margin = new System.Windows.Forms.Padding(8, 8, 0, 0);
			this.DriverUninstallButton.Name = "DriverUninstallButton";
			this.DriverUninstallButton.TabIndex = 4;
			this.DriverUninstallButton.Text = "Uninstall";
			this.DriverUninstallButton.UseVisualStyleBackColor = true;
			this.DriverUninstallButton.Click += new System.EventHandler(this.DriverUninstallButton_Click);
			//
			// DriverNotePanel
			//
			this.DriverNotePanel.Anchor = System.Windows.Forms.AnchorStyles.Left;
			this.DriverNotePanel.AutoSize = true;
			this.DriverNotePanel.AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowAndShrink;
			this.DriverNotePanel.Controls.Add(this.DriverNoteLabel);
			this.DriverNotePanel.Controls.Add(this.DriverDownloadLabel);
			this.DriverNotePanel.Controls.Add(this.DriverLinkLabel);
			this.DriverNotePanel.Margin = new System.Windows.Forms.Padding(0);
			this.DriverNotePanel.Name = "DriverNotePanel";
			this.DriverNotePanel.TabIndex = 5;
			this.DriverNotePanel.WrapContents = false;
			//
			// DriverNoteLabel
			//
			this.DriverNoteLabel.AutoSize = true;
			this.DriverNoteLabel.Margin = new System.Windows.Forms.Padding(8, 8, 0, 0);
			this.DriverNoteLabel.Name = "DriverNoteLabel";
			this.DriverNoteLabel.TabIndex = 0;
			//
			// DriverDownloadLabel
			//
			this.DriverDownloadLabel.AutoSize = true;
			this.DriverDownloadLabel.Margin = new System.Windows.Forms.Padding(8, 8, 0, 0);
			this.DriverDownloadLabel.Name = "DriverDownloadLabel";
			this.DriverDownloadLabel.TabIndex = 1;
			this.DriverDownloadLabel.Text = "Download latest version from";
			//
			// DriverLinkLabel
			//
			this.DriverLinkLabel.AutoSize = true;
			this.DriverLinkLabel.Margin = new System.Windows.Forms.Padding(8, 8, 0, 0);
			this.DriverLinkLabel.Name = "DriverLinkLabel";
			this.DriverLinkLabel.TabIndex = 2;
			this.DriverLinkLabel.LinkClicked += new System.Windows.Forms.LinkLabelLinkClickedEventHandler(this.DriverLinkLabel_LinkClicked);
			//
			// OptionsDriverUserControl
			//
			this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Inherit;
			this.AutoSize = true;
			this.AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowAndShrink;
			this.Controls.Add(this.DriverGroupBox);
			this.Name = "OptionsDriverUserControl";
			this.DriverNotePanel.ResumeLayout(false);
			this.DriverNotePanel.PerformLayout();
			this.DriverLayoutPanel.ResumeLayout(false);
			this.DriverLayoutPanel.PerformLayout();
			this.DriverGroupBox.ResumeLayout(false);
			this.DriverGroupBox.PerformLayout();
			this.ResumeLayout(false);
			this.PerformLayout();
		}

		#endregion

		internal System.Windows.Forms.GroupBox DriverGroupBox;
		internal System.Windows.Forms.TableLayoutPanel DriverLayoutPanel;
		internal System.Windows.Forms.Label DriverLabel;
		internal System.Windows.Forms.TextBox DriverTextBox;
		internal System.Windows.Forms.Button DriverRefreshButton;
		internal System.Windows.Forms.Button DriverInstallButton;
		internal System.Windows.Forms.Button DriverUninstallButton;
		internal System.Windows.Forms.FlowLayoutPanel DriverNotePanel;
		internal System.Windows.Forms.Label DriverNoteLabel;
		internal System.Windows.Forms.Label DriverDownloadLabel;
		internal System.Windows.Forms.LinkLabel DriverLinkLabel;
	}
}
