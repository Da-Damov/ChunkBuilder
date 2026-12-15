using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using ChunkEditor;
using Font = System.Drawing.Font;
using Application = System.Windows.Forms.Application;

namespace ChunkEditor
{
    static class Win32
    {
        public const int WM_HOTKEY = 0x0312;
        public const int VK_F3 = 0x72, VK_F4 = 0x73;
        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    }

    // Маленькое окно захвата: увеличенный HUD + поле, Enter = автозапись в От/До
    sealed class CoordCaptureForm : Form
    {
        public string Result = "";
        public CoordCaptureForm(Bitmap crop, bool intoFrom)
        {
            Text = intoFrom ? "F3 -> координаты для «От»" : "F4 -> координаты для «До»";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(760, 320);
            BackColor = Color.FromArgb(24, 24, 28);

            var zoom = new PictureBox { SizeMode = PictureBoxSizeMode.Zoom, Dock = DockStyle.Top, Height = 200, BackColor = Color.Black };
            using (var big = new Bitmap(crop, new Size(crop.Width * 3, crop.Height * 3)))
                zoom.Image = new Bitmap(big);
            Controls.Add(zoom);

            var lbl = new Label { Text = "Координаты с HUD (X, Y, Z) — Enter запишет их автоматически:", ForeColor = Color.Lime, Font = new Font("Segoe UI", 10, FontStyle.Bold), AutoSize = true, Location = new Point(12, 210) };
            var input = new TextBox { Location = new Point(12, 236), Width = 400, Font = new Font("Consolas", 14, FontStyle.Bold), Text = "(0, 0, 0)" };
            var ok = new Button { Text = "Записать (Enter)", DialogResult = DialogResult.OK, Location = new Point(430, 232), AutoSize = true, Font = new Font("Segoe UI", 11, FontStyle.Bold), BackColor = Color.LightGreen };
            var cancel = new Button { Text = "Отмена", DialogResult = DialogResult.Cancel, Location = new Point(600, 232), AutoSize = true, Font = new Font("Segoe UI", 11) };
            ok.Click += (s, e) =>
            {
                var m = Regex.Match(input.Text, @"\(\s*(-?\d+)\s*,\s*(-?\d+)\s*,\s*(-?\d+)\s*\)");
                if (!m.Success) { MessageBox.Show("Формат: (X, Y, Z)"); DialogResult = DialogResult.None; return; }
                Result = $"({m.Groups[1].Value}, {m.Groups[2].Value}, {m.Groups[3].Value})";
            };
            Controls.Add(lbl); Controls.Add(input); Controls.Add(ok); Controls.Add(cancel);
            AcceptButton = ok; CancelButton = cancel;
            Shown += (s, e) => { input.Focus(); input.SelectAll(); };
        }
    }

    internal sealed class MainForm : Form
    {
        static Label L(string t, bool b = false) => new Label { Text = t, AutoSize = true, Font = new Font("Segoe UI", 10, b ? FontStyle.Bold : FontStyle.Regular), Margin = new Padding(0, 7, 10, 0), Anchor = AnchorStyles.Left };
        static NumericUpDown N(decimal min, decimal max, decimal val, int w = 92, decimal inc = 1, int dec = 0, Color? back = null) => new NumericUpDown { Minimum = min, Maximum = max, Value = val, Width = w, Height = 30, Increment = inc, DecimalPlaces = dec, Font = new Font("Segoe UI", 12, FontStyle.Bold), BackColor = back ?? Color.LightYellow, TextAlign = HorizontalAlignment.Center, Margin = new Padding(0, 3, 22, 3), Anchor = AnchorStyles.Left };
        static Button B(string t, Color? back = null) => new Button { Text = t, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(14, 8, 14, 8), Font = new Font("Segoe UI", 11, FontStyle.Bold), BackColor = back ?? SystemColors.Control, Margin = new Padding(0, 0, 10, 0), UseVisualStyleBackColor = back == null };
        static FlowLayoutPanel Flow(bool v = false) => new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, FlowDirection = v ? FlowDirection.TopDown : FlowDirection.LeftToRight, Margin = new Padding(0, 0, 0, 6) };

        // world / range
        readonly TextBox worldBox = new TextBox { Width = 620, Height = 28, Font = new Font("Segoe UI", 10), Margin = new Padding(0, 3, 10, 3) };
        readonly Label worldStatus = new Label { AutoSize = true, ForeColor = Color.Gray, Margin = new Padding(0, 0, 0, 6) };
        readonly TextBox fromBox = new TextBox { Width = 620, Height = 28, Font = new Font("Segoe UI", 10), Text = "(0, 0, 64)", Margin = new Padding(0, 3, 10, 3) };
        readonly TextBox toBox = new TextBox { Width = 620, Height = 28, Font = new Font("Segoe UI", 10), Margin = new Padding(0, 3, 10, 3) };
        readonly Label captureStatus = new Label { Text = "F3 = «От», F4 = «До» (снимок HUD окна игры + автозапись)", AutoSize = true, ForeColor = Color.Teal, Font = new Font("Segoe UI", 9, FontStyle.Bold), Margin = new Padding(0, 0, 0, 6) };
        readonly TextBox preview = new TextBox { Width = 620, Height = 96, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Font = new Font("Consolas", 9), Margin = new Padding(0, 0, 0, 4) };
        readonly Label previewStatus = new Label { AutoSize = true, Margin = new Padding(0, 0, 0, 8) };
        readonly ComboBox blockBox = new ComboBox { Width = 620, DropDownStyle = ComboBoxStyle.DropDownList, Font = new Font("Segoe UI", 10), Margin = new Padding(0, 3, 10, 3) };
        readonly NumericUpDown dataBox = N(0, 255, 0);

        // type
        readonly RadioButton radioFlat = new RadioButton { Text = "Обычная (плоская)", AutoSize = true, Checked = true, Font = new Font("Segoe UI", 11, FontStyle.Bold), Margin = new Padding(0, 0, 0, 4) };
        readonly RadioButton radioTerrain = new RadioButton { Text = "Рельефная (горы)", AutoSize = true, Font = new Font("Segoe UI", 11, FontStyle.Bold), Margin = new Padding(0, 0, 0, 4) };
        readonly RadioButton radioFields = new RadioButton { Text = "Поля (плоские с рудами)", AutoSize = true, Font = new Font("Segoe UI", 11, FontStyle.Bold), Margin = new Padding(0, 0, 0, 4) };
        readonly RadioButton radioWithFall = new RadioButton { Text = "Горы с водопадами", AutoSize = true, Checked = true, Font = new Font("Segoe UI", 10), Margin = new Padding(0, 0, 0, 4) };
        readonly RadioButton radioNoFall = new RadioButton { Text = "Горы без водопадов", AutoSize = true, Font = new Font("Segoe UI", 10), Margin = new Padding(0) };
        readonly GroupBox mountainType = new GroupBox { Text = "Тип гор", AutoSize = false, Padding = new Padding(10, 6, 14, 10), Margin = new Padding(0, 0, 0, 8) };
        readonly GroupBox terrainParams = new GroupBox { Text = "Параметры генерации", AutoSize = false, Padding = new Padding(10, 6, 14, 12), Margin = new Padding(0, 0, 0, 10) };

        // params (generate tab)
        readonly NumericUpDown numBaseHeight = N(-100, 200, 20);
        readonly NumericUpDown numAmplitude = N(1, 100, 15);
        readonly NumericUpDown numFrequency = N(0.001m, 1m, 0.05m, 92, 0.01m, 3);
        readonly NumericUpDown numFadeWidth = N(0, 32, 8);
        readonly NumericUpDown numCoalFreq = N(0, 100, 30);
        readonly NumericUpDown numIronFreq = N(0, 100, 20);
        readonly NumericUpDown numGoldFreq = N(0, 100, 10);
        readonly NumericUpDown numWaterLevel = N(-100, 200, 0);
        readonly NumericUpDown numSeed = N(0, 999999, 12345, 110);
        readonly NumericUpDown numFlatHeight = N(-100, 200, 0);
        readonly NumericUpDown numRiverDepth = N(1, 20, 5);
        readonly NumericUpDown numCloudHeight = N(50, 300, 80);
        readonly NumericUpDown numCloudChance = N(0, 100, 50);
        readonly NumericUpDown numSunLevel = N(0, 15, 1, 92, 1, 0, Color.LightGreen);

        // params (beautiful tab)
        readonly NumericUpDown bBase = N(-100, 200, 30);
        readonly NumericUpDown bAmp = N(1, 100, 55);
        readonly NumericUpDown bFreq = N(0.001m, 1m, 0.04m, 92, 0.01m, 3);
        readonly NumericUpDown bFade = N(0, 32, 10);
        readonly NumericUpDown bWater = N(-100, 200, 0);
        readonly NumericUpDown bSeed = N(0, 999999, 12345, 110);
        readonly NumericUpDown bSun = N(0, 15, 1, 92, 1, 0, Color.LightGreen);
        readonly NumericUpDown bCoal = N(0, 100, 1);
        readonly NumericUpDown bIron = N(0, 100, 1);
        readonly NumericUpDown bGold = N(0, 100, 1);
        readonly NumericUpDown bRiver = N(1, 20, 5);
        readonly RadioButton bWithFall = new RadioButton { Text = "С водопадами", AutoSize = true, Checked = true, Font = new Font("Segoe UI", 10), Margin = new Padding(0, 0, 16, 0) };
        readonly RadioButton bNoFall = new RadioButton { Text = "Без водопадов", AutoSize = true, Font = new Font("Segoe UI", 10) };
        readonly Label bStatus = new Label { AutoSize = true, ForeColor = Color.Green, Font = new Font("Segoe UI", 11), Margin = new Padding(0, 8, 0, 0) };

        // actions
        readonly Button btnGenerateTerrain = B("Сгенерировать");
        readonly Button btnBeautifulWorld = B("КРАСИВЫЙ МИР", Color.LightCoral);
        readonly Button btnLightChunks = B("Осветить чанки", Color.LightBlue);
        readonly Button btnRebuildChunks = B("Пересоздать с освещением", Color.LightGreen);
        readonly Button generateButton = B("Сгенерировать (плоская)");
        readonly Button clearButton = B("Очистить");
        readonly Label terrainStatus = new Label { AutoSize = true, ForeColor = Color.Green, Font = new Font("Segoe UI", 11), Margin = new Padding(0, 6, 0, 0) };

        // previews
        readonly Panel scrollPanel = new Panel { AutoScroll = true, Dock = DockStyle.Fill };
        readonly GroupBox previewBox2D = new GroupBox { Text = "2D Карта рельефа (срез по Y)", AutoSize = false, Padding = new Padding(10, 6, 12, 10), Margin = new Padding(0, 0, 14, 10) };
        readonly PictureBox terrainMap2D = new PictureBox { Size = new Size(560, 280), BackColor = Color.SkyBlue, BorderStyle = BorderStyle.FixedSingle };
        readonly Label mapInfo2D = new Label { AutoSize = true, ForeColor = Color.Gray, Font = new Font("Segoe UI", 10) };
        readonly GroupBox previewBox3D = new GroupBox { Text = "3D Проекция (ЛКМ + мышь = вращение)", AutoSize = false, Padding = new Padding(10, 6, 12, 10), Margin = new Padding(0, 0, 14, 10) };
        readonly PictureBox terrainMap3D = new PictureBox { Size = new Size(620, 420), BackColor = Color.FromArgb(240, 240, 240), BorderStyle = BorderStyle.FixedSingle, Cursor = Cursors.Hand };
        readonly Label mapInfo3D = new Label { AutoSize = true, ForeColor = Color.Gray, Font = new Font("Segoe UI", 10) };
        readonly Panel instructionPanel = new Panel { AutoScroll = true, Size = new Size(430, 520), BackColor = Color.FromArgb(20, 20, 20), BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, 0, 0, 10) };
        readonly Label instructionLabel = new Label { Text = "", ForeColor = Color.Lime, Font = new Font("Consolas", 10), AutoSize = true, Location = new Point(14, 14), MaximumSize = new Size(400, 0) };

        readonly TabControl tabs = new TabControl { Dock = DockStyle.Fill };
        readonly TabPage tabGenerate = new TabPage("1. Генерация");
        readonly TabPage tabBeautiful = new TabPage("2. Красивый мир");
        readonly TabPage tabCopy = new TabPage("3. Копирование");
        readonly TabPage tabModel = new TabPage("4. 3D Модель");
        readonly TabPage tabImage = new TabPage("5. Импорт изображения");
        readonly TextBox world2Box = new TextBox { Width = 620 };
        readonly TextBox copyFromBox = new TextBox { Width = 620 };
        readonly TextBox copyToBox = new TextBox { Width = 620 };
        readonly TextBox copyDestBox = new TextBox { Width = 620 };
        readonly TextBox copyPreview = new TextBox { Width = 620, Height = 120, Multiline = true, ReadOnly = true };
        readonly Button copyButton = B("Копировать");

        float rotationX = 30, rotationY = 45; bool isDragging3D; Point lastMousePos3D;
        const ushort AIR_ID = 1, WATER_ID = 10, SNOW_ID = 11, GOLD_ID = 12, IRON_ID = 13, COAL_ID = 21;
        const int HK_FROM = 1, HK_TO = 2;

        sealed class GenParams
        {
            public int BaseH, Amp, Water, Fade, Flat, Seed, RiverDepth, Coal, Iron, Gold;
            public double Freq; public bool Waterfall, Beautiful; public byte Sun;
            public SimpleNoise Noise, Ore, River;
        }

        public MainForm()
        {
            Text = "Редактор чанков Block Story";
            ClientSize = new Size(1500, 960);
            StartPosition = FormStartPosition.CenterScreen;
            tabs.TabPages.Add(tabGenerate); tabs.TabPages.Add(tabBeautiful); tabs.TabPages.Add(tabCopy); tabs.TabPages.Add(tabModel); tabs.TabPages.Add(tabImage);
            Controls.Add(tabs);
            SetupGenerateTab(); SetupBeautifulTab(); SetupCopyTab();
            tabModel.Controls.Add(new Label { Text = "Импорт 3D модели (.vox) - в разработке", AutoSize = true, Location = new Point(12, 12) });
            tabImage.Controls.Add(new Label { Text = "Импорт изображения - в разработке", AutoSize = true, Location = new Point(12, 12) });
            UpdateBlockList(); UpdatePreview(); UpdateWorldStatus(); UpdateInstructionText();
            numBaseHeight.ValueChanged += (s, e) => UpdateMaps();
            numAmplitude.ValueChanged += (s, e) => UpdateMaps();
            numFrequency.ValueChanged += (s, e) => UpdateMaps();
            numWaterLevel.ValueChanged += (s, e) => UpdateMaps();
            numSeed.ValueChanged += (s, e) => UpdateMaps();
            numFlatHeight.ValueChanged += (s, e) => UpdateMaps();
            terrainMap3D.MouseDown += (s, e) => { if (e.Button == MouseButtons.Left) { isDragging3D = true; lastMousePos3D = e.Location; } };
            terrainMap3D.MouseMove += (s, e) => { if (!isDragging3D) return; rotationY += (e.X - lastMousePos3D.X) * 0.5f; rotationX += (e.Y - lastMousePos3D.Y) * 0.5f; rotationX = Math.Max(5, Math.Min(85, rotationX)); rotationY = ((rotationY % 360) + 360) % 360; lastMousePos3D = e.Location; UpdateTerrainMap3D(); };
            terrainMap3D.MouseUp += (s, e) => isDragging3D = false;
            radioTerrain.CheckedChanged += (s, e) => UpdateVisibility();
            radioFields.CheckedChanged += (s, e) => UpdateVisibility();
            radioFlat.CheckedChanged += (s, e) => UpdateVisibility();
            UpdateVisibility();
            Load += (s, e) => { Win32.RegisterHotKey(Handle, HK_FROM, 0, Win32.VK_F3); Win32.RegisterHotKey(Handle, HK_TO, 0, Win32.VK_F4); };
            FormClosing += (s, e) => { Win32.UnregisterHotKey(Handle, HK_FROM); Win32.UnregisterHotKey(Handle, HK_TO); };
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Win32.WM_HOTKEY)
            {
                int id = m.WParam.ToInt32();
                if (id == HK_FROM) CaptureCoords(true);
                else if (id == HK_TO) CaptureCoords(false);
            }
            base.WndProc(ref m);
        }

        // F3/F4: снимок HUD окна, которое сейчас в фокусе (игра), маленькое окно, автозапись
        void CaptureCoords(bool intoFrom)
        {
            IntPtr fg = Win32.GetForegroundWindow();
            if (fg == IntPtr.Zero || fg == Handle)
            {
                captureStatus.Text = "Сначала кликни по игре, потом F3/F4!";
                captureStatus.ForeColor = Color.Red;
                return;
            }
            Win32.GetWindowRect(fg, out var r);
            int h = 170;
            int w = Math.Min(r.Right - r.Left, 640);
            var area = new Rectangle(r.Left, r.Bottom - h, w, h);
            if (area.Width <= 0 || area.Height <= 0) { captureStatus.Text = "Не смог снять экран окна"; captureStatus.ForeColor = Color.Red; return; }
            using var crop = new Bitmap(area.Width, area.Height);
            using (var g = Graphics.FromImage(crop)) g.CopyFromScreen(area.Location, Point.Empty, area.Size);
            using var dlg = new CoordCaptureForm(crop, intoFrom);
            if (dlg.ShowDialog(this) == DialogResult.OK && !string.IsNullOrEmpty(dlg.Result))
            {
                if (intoFrom) fromBox.Text = dlg.Result; else toBox.Text = dlg.Result;
                captureStatus.Text = (intoFrom ? "F3 -> «От» = " : "F4 -> «До» = ") + dlg.Result;
                captureStatus.ForeColor = Color.Green;
            }
        }

        void UpdateVisibility()
        {
            bool any = radioTerrain.Checked || radioFields.Checked;
            terrainParams.Visible = any; mountainType.Visible = radioTerrain.Checked;
            previewBox2D.Visible = any; previewBox3D.Visible = any; instructionPanel.Visible = any;
            if (any) UpdateMaps();
        }
        void UpdateMaps() { UpdateTerrainMap2D(); UpdateTerrainMap3D(); }

        // ===== GENERATE TAB =====
        void SetupGenerateTab()
        {
            tabGenerate.Controls.Add(scrollPanel);
            var root = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top, Padding = new Padding(12) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            for (int i = 0; i < 15; i++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            scrollPanel.Controls.Add(root);
            var wf = Flow(); wf.Controls.Add(L("Папка мира:", true)); wf.Controls.Add(worldBox);
            var br = B("Обзор"); br.Click += (s, e) => { using var d = new FolderBrowserDialog(); if (d.ShowDialog() == DialogResult.OK) worldBox.Text = d.SelectedPath; }; wf.Controls.Add(br);
            root.Controls.Add(wf, 0, 0); root.Controls.Add(worldStatus, 0, 1);
            root.Controls.Add(new Label { Text = "Числа как на FPS: (X, Y, Z). Второе - глубина, третье - высота.", AutoSize = true, ForeColor = Color.Gray, Margin = new Padding(0, 0, 0, 6) }, 0, 2);
            var ff = Flow(); ff.Controls.Add(L("От:", true)); ff.Controls.Add(fromBox); root.Controls.Add(ff, 0, 3);
            var tf = Flow(); tf.Controls.Add(L("До:", true)); tf.Controls.Add(toBox); root.Controls.Add(tf, 0, 4);
            root.Controls.Add(captureStatus, 0, 5);
            root.Controls.Add(preview, 0, 6); root.Controls.Add(previewStatus, 0, 7);
            var bf = Flow(); bf.Controls.Add(L("Блок:", true)); bf.Controls.Add(blockBox); root.Controls.Add(bf, 0, 8);
            var df = Flow(); df.Controls.Add(L("Data:", true)); df.Controls.Add(dataBox); root.Controls.Add(df, 0, 9);
            var tyf = Flow(true); tyf.Controls.Add(radioFlat); tyf.Controls.Add(radioTerrain); tyf.Controls.Add(radioFields); root.Controls.Add(tyf, 0, 10);
            var fall = Flow(true); fall.Margin = new Padding(0); fall.Controls.Add(radioWithFall); fall.Controls.Add(radioNoFall); fall.Location = new Point(14, 26);
            mountainType.Controls.Add(fall);
            mountainType.Size = new Size(Math.Max(radioWithFall.PreferredSize.Width, radioNoFall.PreferredSize.Width) + 44, 26 + radioWithFall.PreferredSize.Height + radioNoFall.PreferredSize.Height + 20);
            root.Controls.Add(mountainType, 0, 11);
            var grid = new TableLayoutPanel { ColumnCount = 6, RowCount = 7, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Location = new Point(14, 32) };
            for (int c = 0; c < 6; c++) grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            for (int r = 0; r < 7; r++) grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            void Pair(int c, int r, string t, NumericUpDown n, bool b = false) { grid.Controls.Add(L(t, b), c, r); grid.Controls.Add(n, c + 1, r); }
            Pair(0, 0, "Базовая высота (Y):", numBaseHeight); Pair(0, 1, "Амплитуда гор:", numAmplitude); Pair(0, 2, "Частота шума:", numFrequency); Pair(0, 3, "Сглаживание:", numFadeWidth); Pair(0, 4, "Частота угля (%):", numCoalFreq); Pair(0, 5, "Частота железа (%):", numIronFreq); Pair(0, 6, "Частота золота (%):", numGoldFreq);
            Pair(2, 0, "Уровень воды (Y):", numWaterLevel); Pair(2, 1, "Сид шума:", numSeed); Pair(2, 2, "Высота плоского:", numFlatHeight); Pair(2, 3, "Глубина рек:", numRiverDepth);
            Pair(4, 0, "Высота облаков:", numCloudHeight); Pair(4, 1, "Шанс облаков (%):", numCloudChance); Pair(4, 2, "Яркость воздуха (data):", numSunLevel, true);
            int gw = grid.PreferredSize.Width, gh = grid.PreferredSize.Height;
            var btns = Flow(); btns.Margin = new Padding(0); btns.Controls.Add(btnGenerateTerrain); btns.Controls.Add(btnBeautifulWorld); btns.Controls.Add(btnLightChunks); btns.Controls.Add(btnRebuildChunks); btns.Location = new Point(14, 32 + gh + 14);
            int bh = btns.PreferredSize.Height;
            terrainStatus.Location = new Point(14, 32 + gh + 14 + bh + 10);
            terrainParams.Controls.Add(grid); terrainParams.Controls.Add(btns); terrainParams.Controls.Add(terrainStatus);
            terrainParams.Size = new Size(Math.Max(gw, btns.PreferredSize.Width) + 30, 32 + gh + 14 + bh + 10 + terrainStatus.PreferredSize.Height + 18);
            root.Controls.Add(terrainParams, 0, 12);
            terrainMap2D.Location = new Point(12, 30); mapInfo2D.Location = new Point(12, 30 + terrainMap2D.Height + 8);
            previewBox2D.Controls.Add(terrainMap2D); previewBox2D.Controls.Add(mapInfo2D);
            previewBox2D.Size = new Size(terrainMap2D.Width + 24, 30 + terrainMap2D.Height + 8 + mapInfo2D.PreferredSize.Height + 14);
            terrainMap3D.Location = new Point(12, 30); mapInfo3D.Location = new Point(12, 30 + terrainMap3D.Height + 8);
            previewBox3D.Controls.Add(terrainMap3D); previewBox3D.Controls.Add(mapInfo3D);
            previewBox3D.Size = new Size(terrainMap3D.Width + 24, 30 + terrainMap3D.Height + 8 + mapInfo3D.PreferredSize.Height + 14);
            instructionPanel.Controls.Add(instructionLabel);
            var pv = Flow(); pv.WrapContents = true; pv.Controls.Add(previewBox2D); pv.Controls.Add(previewBox3D); pv.Controls.Add(instructionPanel);
            root.Controls.Add(pv, 0, 13);
            var bot = Flow(); bot.Padding = new Padding(0, 10, 0, 0); bot.Controls.Add(generateButton); bot.Controls.Add(clearButton); root.Controls.Add(bot, 0, 14);
            worldBox.TextChanged += (s, e) => UpdateWorldStatus();
            fromBox.TextChanged += (s, e) => UpdatePreview();
            toBox.TextChanged += (s, e) => UpdatePreview();
            blockBox.SelectedIndexChanged += (s, e) => UpdatePreview();
            dataBox.ValueChanged += (s, e) => UpdatePreview();
            btnGenerateTerrain.Click += OnGenerateTerrain;
            btnBeautifulWorld.Click += OnBeautifulWorld;
            btnLightChunks.Click += OnLightChunks;
            btnRebuildChunks.Click += OnRebuildChunks;
            generateButton.Click += OnGenerate;
            clearButton.Click += OnClear;
        }

        // ===== BEAUTIFUL TAB =====
        void SetupBeautifulTab()
        {
            var host = new Panel { AutoScroll = true, Dock = DockStyle.Fill };
            tabBeautiful.Controls.Add(host);
            var root = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top, Padding = new Padding(16) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            for (int i = 0; i < 6; i++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            host.Controls.Add(root);
            root.Controls.Add(new Label { Text = "Генератор красивого мира: горы, реки, озёра, водопады, снег, руды + свет.", AutoSize = true, Font = new Font("Segoe UI", 12, FontStyle.Bold), Margin = new Padding(0, 0, 0, 10) }, 0, 0);
            var presets = Flow();
            void Preset(string name, Action a) { var b = B(name); b.Click += (s, e) => a(); presets.Controls.Add(b); }
            Preset("Снежные горы", () => { bBase.Value = 30; bAmp.Value = 55; bFreq.Value = 0.04m; bFade.Value = 10; bWater.Value = 0; bCoal.Value = 1; bIron.Value = 1; bGold.Value = 1; bRiver.Value = 5; });
            Preset("Стандарт", () => { bBase.Value = 20; bAmp.Value = 15; bFreq.Value = 0.05m; bFade.Value = 8; bWater.Value = 0; bCoal.Value = 30; bIron.Value = 20; bGold.Value = 10; bRiver.Value = 5; });
            Preset("Острова", () => { bBase.Value = 5; bAmp.Value = 20; bFreq.Value = 0.04m; bFade.Value = 8; bWater.Value = 15; bCoal.Value = 5; bIron.Value = 5; bGold.Value = 3; bRiver.Value = 4; });
            Preset("Поля", () => { bBase.Value = 10; bAmp.Value = 2; bFreq.Value = 0.1m; bFade.Value = 4; bWater.Value = 0; bCoal.Value = 30; bIron.Value = 20; bGold.Value = 10; bRiver.Value = 3; });
            root.Controls.Add(presets, 0, 1);
            var grid = new TableLayoutPanel { ColumnCount = 6, RowCount = 4, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            for (int c = 0; c < 6; c++) grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            for (int r = 0; r < 4; r++) grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            void Pair(int c, int r, string t, NumericUpDown n, bool b = false) { grid.Controls.Add(L(t, b), c, r); grid.Controls.Add(n, c + 1, r); }
            Pair(0, 0, "Базовая высота (Y):", bBase); Pair(0, 1, "Амплитуда гор:", bAmp); Pair(0, 2, "Частота шума:", bFreq); Pair(0, 3, "Сглаживание:", bFade);
            Pair(2, 0, "Уровень воды (Y):", bWater); Pair(2, 1, "Сид шума:", bSeed); Pair(2, 2, "Глубина рек:", bRiver); Pair(2, 3, "Яркость воздуха:", bSun, true);
            Pair(4, 0, "Уголь (%):", bCoal); Pair(4, 1, "Железо (%):", bIron); Pair(4, 2, "Золото (%):", bGold);
            root.Controls.Add(grid, 0, 2);
            var wf = Flow(); wf.Controls.Add(bWithFall); wf.Controls.Add(bNoFall); root.Controls.Add(wf, 0, 3);
            var go = B("СГЕНЕРИРОВАТЬ КРАСИВЫЙ МИР", Color.LightCoral); go.Font = new Font("Segoe UI", 14, FontStyle.Bold);
            go.Click += (s, e) =>
            {
                var p = new GenParams { BaseH = (int)bBase.Value, Amp = (int)bAmp.Value, Freq = (double)bFreq.Value, Fade = (int)bFade.Value, Water = (int)bWater.Value, Seed = (int)bSeed.Value, RiverDepth = (int)bRiver.Value, Coal = (int)bCoal.Value, Iron = (int)bIron.Value, Gold = (int)bGold.Value, Sun = (byte)bSun.Value, Waterfall = bWithFall.Checked, Beautiful = true, Flat = 0 };
                p.Noise = new SimpleNoise(p.Seed); p.Ore = new SimpleNoise(p.Seed + 3000); p.River = new SimpleNoise(p.Seed + 1000);
                RunGeneration("КРАСИВЫЙ МИР готов!", p, false, bStatus);
            };
            var gf = Flow(); gf.Controls.Add(go); gf.Controls.Add(bStatus); root.Controls.Add(gf, 0, 4);
            root.Controls.Add(new Label { Text = "Диапазон «От / До» берётся с вкладки «1. Генерация».\nКоординаты ставь клавишами F3 / F4 прямо из игры.\nСуществующие чанки не перезаписываются.", AutoSize = true, ForeColor = Color.Gray, Font = new Font("Segoe UI", 10), Margin = new Padding(0, 10, 0, 0) }, 0, 5);
        }

        void SetupCopyTab()
        {
            var f = Flow(true); f.Padding = new Padding(12);
            f.Controls.Add(L("Мир-назначение:", true)); f.Controls.Add(world2Box);
            f.Controls.Add(L("Копировать из:", true)); f.Controls.Add(copyFromBox);
            f.Controls.Add(L("Копировать в:", true)); f.Controls.Add(copyToBox);
            f.Controls.Add(L("Смещение:", true)); f.Controls.Add(copyDestBox);
            f.Controls.Add(L("Предпросмотр:", true)); f.Controls.Add(copyPreview);
            copyButton.Click += OnCopy; f.Controls.Add(copyButton);
            tabCopy.Controls.Add(f);
        }

        void UpdateInstructionText()
        {
            instructionLabel.Text =
"=====================================\n  ИНСТРУКЦИЯ\n=====================================\n\nДелай копию мира перед\nэкспериментами!\n\n=====================================\n  F3 / F4\n=====================================\n\n1. Кликни по окну игры.\n2. Нажми F3 -> снимется HUD,\n   в маленьком окне введи\n   координаты -> Enter.\n   Они АВТОМАТИЧЕСКИ попадут\n   в поле «От».\n3. Нажми F4 -> то же для «До».\n\n=====================================\n  ВКЛАДКА 2: КРАСИВЫЙ МИР\n=====================================\n\nПресеты + свои настройки гор.\nГенерирует в диапазоне От/До.\n\n=====================================\n  ЯРКОСТЬ ВОЗДУХА (data)\n=====================================\n\nВОЗДУХ id=1: data=яркость (1)\nВОДА id=10: data=0\nБлоки: data=яркость\n\n=====================================\n  РУДЫ\n=====================================\n\nУголь ID=21, Железо ID=13,\nЗолото ID=12. % = шанс.\n\n=====================================\n  КНОПКИ\n=====================================\n\nСГЕНЕРИРОВАТЬ - рельеф data=0\nКРАСИВЫЙ МИР - всё + свет\nОСВЕТИТЬ - свет в готовые\nПЕРЕСОЗДАТЬ - удалить+создать\n  (⚠️ постройки!)\n\n=====================================";
        }

        // ===== PREVIEWS =====
        void UpdateTerrainMap2D()
        {
            if (!radioTerrain.Checked && !radioFields.Checked) return;
            int width = 560, height = 280; var bitmap = new Bitmap(width, height);
            int baseHeight = (int)numBaseHeight.Value, amplitude = (int)numAmplitude.Value;
            double frequency = (double)numFrequency.Value; int waterLevel = (int)numWaterLevel.Value, seed = (int)numSeed.Value;
            var noise = new SimpleNoise(seed); int yRange = 128, yCenter = baseHeight;
            using var g = Graphics.FromImage(bitmap); g.Clear(Color.FromArgb(135, 206, 235));
            for (int px = 0; px < width; px++)
            {
                double h = noise.FractalNoise(px * 2, 0, 4, frequency, amplitude); int surfaceY = yCenter + (int)h;
                for (int py = 0; py < height; py++)
                {
                    int worldY = yCenter + yRange / 2 - py; Color color;
                    if (worldY >= surfaceY) color = worldY < waterLevel ? Color.FromArgb(100, 150, 255) : Color.FromArgb(135, 206, 235);
                    else if (worldY == surfaceY - 1) { if (amplitude >= 50 && worldY > baseHeight + amplitude * 0.7) color = Color.White; else if (surfaceY <= waterLevel + 2) color = Color.FromArgb(210, 180, 100); else color = Color.FromArgb(50, 180, 50); }
                    else if (worldY >= surfaceY - 4) color = Color.FromArgb(139, 90, 43);
                    else color = Color.FromArgb(128, 128, 128);
                    bitmap.SetPixel(px, py, color);
                }
            }
            using var gp = new Pen(Color.FromArgb(120, 0, 0, 0), 1) { DashStyle = DashStyle.Dot };
            for (int i = 1; i < 10; i++) g.DrawLine(gp, i * width / 10, 0, i * width / 10, height);
            for (int i = 1; i < 8; i++) g.DrawLine(gp, 0, i * height / 8, width, i * height / 8);
            int wpy = (yCenter + yRange / 2 - waterLevel) * height / yRange;
            if (wpy >= 0 && wpy < height) { using var wp = new Pen(Color.FromArgb(0, 100, 255), 2); g.DrawLine(wp, 0, wpy, width, wpy); }
            using var lf = new Font("Consolas", 9, FontStyle.Bold); using var lb = new SolidBrush(Color.White);
            for (int i = 0; i <= 4; i++) g.DrawString($"Y={yCenter + yRange / 2 - i * yRange / 4}", lf, lb, 5, i * height / 4 + 2);
            terrainMap2D.Image?.Dispose(); terrainMap2D.Image = bitmap;
            mapInfo2D.Text = $"Размер: {width * 2}x{yRange} | Поверхность: Y={baseHeight}+/-{amplitude} | Вода: Y={waterLevel}";
        }

        void UpdateTerrainMap3D()
        {
            if (!radioTerrain.Checked && !radioFields.Checked) return;
            int width = 620, height = 420; var bitmap = new Bitmap(width, height);
            int baseHeight = (int)numBaseHeight.Value, amplitude = (int)numAmplitude.Value;
            double frequency = (double)numFrequency.Value; int waterLevel = (int)numWaterLevel.Value, seed = (int)numSeed.Value;
            var noise = new SimpleNoise(seed);
            using var g = Graphics.FromImage(bitmap); g.Clear(Color.FromArgb(240, 240, 240)); g.SmoothingMode = SmoothingMode.AntiAlias;
            int gridSize = 48; float scale = 6.0f, hw = scale, hh = scale * 0.5f;
            float rxr = rotationX * (float)Math.PI / 180, ryr = rotationY * (float)Math.PI / 180;
            float cosR = (float)Math.Cos(ryr), sinR = (float)Math.Sin(ryr);
            var cols = new List<(int gx, int gz, int sy, float d)>(); int minY = int.MaxValue;
            for (int gx = 0; gx < gridSize; gx++) for (int gz = 0; gz < gridSize; gz++)
            { double h = noise.FractalNoise(gx * 2, gz * 2, 4, frequency, amplitude); int sy = baseHeight + (int)h; if (sy < minY) minY = sy; float rx = gx * cosR - gz * sinR, rz = gx * sinR + gz * cosR; cols.Add((gx, gz, sy, rx + rz)); }
            cols.Sort((a, b) => a.d.CompareTo(b.d));
            float cx = width / 2f, cy = height / 2f + 130f;
            using var wB = new SolidBrush(Color.FromArgb(100, 150, 255)); using var sB = new SolidBrush(Color.FromArgb(210, 180, 100)); using var gB = new SolidBrush(Color.FromArgb(50, 180, 50)); using var snB = new SolidBrush(Color.White);
            using var wL = new SolidBrush(Color.FromArgb(70, 105, 180)); using var wR = new SolidBrush(Color.FromArgb(50, 80, 140)); using var sL = new SolidBrush(Color.FromArgb(150, 125, 70)); using var sR = new SolidBrush(Color.FromArgb(110, 90, 50)); using var gL = new SolidBrush(Color.FromArgb(35, 125, 35)); using var gR = new SolidBrush(Color.FromArgb(25, 90, 25)); using var snL = new SolidBrush(Color.FromArgb(200, 200, 200)); using var snR = new SolidBrush(Color.FromArgb(180, 180, 180));
            foreach (var (gx, gz, sy, _) in cols)
            {
                float rx = gx * cosR - gz * sinR, rz = gx * sinR + gz * cosR;
                float ix = (rx - rz) * hw, iy = (rx + rz) * hh;
                float colH = (sy - minY) * scale * 0.35f + 2f;
                float sx = cx + ix, syy = cy - iy * (float)Math.Cos(rxr) - colH;
                if (sx < -30 || sx > width + 30 || syy < -30 || syy > height + 30) continue;
                bool isW = sy <= waterLevel, isS = !isW && sy <= waterLevel + 2, isSn = amplitude >= 50 && sy > baseHeight + amplitude * 0.7;
                Brush t, l, r;
                if (isW) { t = wB; l = wL; r = wR; } else if (isSn) { t = snB; l = snL; r = snR; } else if (isS) { t = sB; l = sL; r = sR; } else { t = gB; l = gL; r = gR; }
                float ty = syy, by = syy + colH;
                var pT = new PointF(sx, ty); var pR = new PointF(sx + hw, ty + hh); var pB = new PointF(sx, ty + 2 * hh); var pL = new PointF(sx - hw, ty + hh);
                var pBB = new PointF(sx, by + 2 * hh); var pLB = new PointF(sx - hw, by + hh); var pRB = new PointF(sx + hw, by + hh);
                g.FillPolygon(l, new[] { pL, pB, pBB, pLB }); g.FillPolygon(r, new[] { pB, pR, pRB, pBB }); g.FillPolygon(t, new[] { pT, pR, pB, pL });
            }
            using var inf = new Font("Consolas", 11, FontStyle.Bold); using var ib = new SolidBrush(Color.Black);
            g.DrawString($"Угол: {rotationX:F0}/{rotationY:F0}", inf, ib, 10, 10);
            terrainMap3D.Image?.Dispose(); terrainMap3D.Image = bitmap;
            mapInfo3D.Text = $"3D | ЛКМ+мышь=вращение | База: Y={baseHeight}, Вода: Y={waterLevel}";
        }

        // ===== STATE =====
        void UpdateBlockList() { blockBox.Items.Clear(); foreach (var e in BlockCatalog.All) blockBox.Items.Add(e); if (blockBox.Items.Count > 0) blockBox.SelectedIndex = 0; }
        void UpdatePreview()
        {
            if (!HudPoint.TryParse(fromBox.Text, out var from, out _)) { preview.Text = "Введите От."; previewStatus.Text = "Диапазон: не указано"; return; }
            HudPoint to;
            if (string.IsNullOrWhiteSpace(toBox.Text)) to = new HudPoint(from.ScreenX, from.ScreenY, from.ScreenZ);
            else if (!HudPoint.TryParse(toBox.Text, out to, out _)) { preview.Text = "Введите До."; previewStatus.Text = "Диапазон: не указано"; return; }
            var span = ChunkSpan.Between(from, to);
            preview.Text = $"От (HUD): ({from.ScreenX}, {from.ScreenY}, {from.ScreenZ})\nДо (HUD): ({to.ScreenX}, {to.ScreenY}, {to.ScreenZ})\nОт (мир): ({from.WorldX}, {from.WorldY}, {from.WorldZ})\nДо (мир): ({to.WorldX}, {to.WorldY}, {to.WorldZ})\nЧанки: ({span.Cx0}, {span.Cy0}, {span.Cz0}) -> ({span.Cx1}, {span.Cy1}, {span.Cz1})";
            previewStatus.Text = $"Чанков: {span.Count:N0}"; previewStatus.ForeColor = span.Count > 10000 ? Color.Orange : Color.Green;
        }
        void UpdateWorldStatus()
        {
            var p = worldBox.Text.Trim();
            if (string.IsNullOrEmpty(p)) { worldStatus.Text = "Выберите папку мира."; worldStatus.ForeColor = Color.Gray; return; }
            if (!Directory.Exists(p)) { worldStatus.Text = "Папка не существует."; worldStatus.ForeColor = Color.Red; return; }
            worldStatus.Text = $"Найдено чанков: {Directory.GetFiles(p, "*.chunk", SearchOption.AllDirectories).Length:N0}"; worldStatus.ForeColor = Color.Green;
        }
        bool TryGetRange(out string path, out ChunkSpan span)
        {
            path = worldBox.Text.Trim(); span = default;
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) { MessageBox.Show("Укажите папку мира!"); return false; }
            if (!HudPoint.TryParse(fromBox.Text, out var from, out _)) { MessageBox.Show("Введите 'От'"); return false; }
            HudPoint to;
            if (string.IsNullOrWhiteSpace(toBox.Text)) to = new HudPoint(from.ScreenX + 32, from.ScreenY + 32, from.ScreenZ + 32);
            else if (!HudPoint.TryParse(toBox.Text, out to, out _)) { MessageBox.Show("Введите 'До'"); return false; }
            span = ChunkSpan.Between(from, to);
            if (span.Count > 10000 && MessageBox.Show($"Диапазон {span.Count:N0} чанков. Продолжить?", "Внимание", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return false;
            return true;
        }
        GenParams ReadParams(bool beautiful, byte sun)
        {
            var p = new GenParams { BaseH = (int)numBaseHeight.Value, Amp = (int)numAmplitude.Value, Freq = (double)numFrequency.Value, Water = (int)numWaterLevel.Value, Fade = (int)numFadeWidth.Value, Flat = (int)numFlatHeight.Value, Seed = (int)numSeed.Value, RiverDepth = (int)numRiverDepth.Value, Coal = (int)numCoalFreq.Value, Iron = (int)numIronFreq.Value, Gold = (int)numGoldFreq.Value, Waterfall = radioWithFall.Checked, Beautiful = beautiful, Sun = sun };
            p.Noise = new SimpleNoise(p.Seed); p.Ore = new SimpleNoise(p.Seed + 3000); p.River = new SimpleNoise(p.Seed + 1000); return p;
        }

        // ===== CORE =====
        bool GenerateChunk(string root, int cx, int cy, int cz, GenParams p, ChunkSpan span)
        {
            string dir = Path.Combine(root, ChunkFiles.RegionName(cx, cy, cz));
            string file = Path.Combine(dir, ChunkFiles.ChunkName(cx, cy, cz));
            if (File.Exists(file)) return false;
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            var blocks = new (ushort id, byte data)[ChunkFiles.TotalBlocks];
            int wx = cx * 32, wy = cy * 32, wz = cz * 32;
            ushort air = AIR_ID, water = WATER_ID, sand = 9, dirt = 7, grass = 3, stone = 8;
            var heights = new int[32, 32]; var isRiver = new bool[32, 32]; var isFall = new bool[32, 32];
            var rnd = new Random(p.Seed + cx * 1000 + cz);
            for (int lx = 0; lx < 32; lx++) for (int lz = 0; lz < 32; lz++)
            {
                int gx = wx + lx, gz = wz + lz;
                int dist = Math.Min(Math.Min(gx - span.OriginX, span.LastX - gx), Math.Min(gz - span.OriginZ, span.LastZ - gz));
                double blend = p.Fade > 0 && dist < p.Fade ? (double)dist / p.Fade : 1.0;
                double h = p.Noise.FractalNoise(gx, gz, 4, p.Freq, p.Amp);
                if (p.Beautiful) { double h2 = p.Noise.FractalNoise(gx * 0.5, gz * 0.5, 2, p.Freq * 0.5, p.Amp * 0.5); h = (h + h2) * 0.5; }
                int surf = (int)((p.BaseH + (int)h) * blend + p.Flat * (1.0 - blend));
                heights[lx, lz] = surf;
                if (p.Beautiful) { double rv = p.River.FractalNoise(gx * 0.3, gz * 0.3, 3, 0.08, 1.0); if (rv < -0.3 && surf > p.Water + 2) { isRiver[lx, lz] = true; heights[lx, lz] = surf - p.RiverDepth; } }
            }
            if (p.Waterfall) for (int lx = 1; lx < 31; lx++) for (int lz = 1; lz < 31; lz++)
            { int d = Math.Max(Math.Abs(heights[lx - 1, lz] - heights[lx + 1, lz]), Math.Abs(heights[lx, lz - 1] - heights[lx, lz + 1])); if (d > 6 && heights[lx, lz] > p.Water + 5) isFall[lx, lz] = true; }
            for (int lx = 0; lx < 32; lx++) for (int lz = 0; lz < 32; lz++)
            {
                int gx = wx + lx, gz = wz + lz; int surf = heights[lx, lz];
                for (int ly = 0; ly < 32; ly++)
                {
                    int gy = wy + ly; int idx = ly + lz * 32 + lx * 1024;
                    if (gy >= surf) { if (gy < p.Water) blocks[idx] = (water, (byte)0); else if (isRiver[lx, lz] && gy < surf + p.RiverDepth) blocks[idx] = (water, (byte)0); else blocks[idx] = (air, p.Sun); }
                    else if (gy == surf - 1) { bool snow = p.Amp >= 50 && gy > p.BaseH + p.Amp * 0.7; ushort top = snow ? SNOW_ID : (isRiver[lx, lz] || surf <= p.Water + 2 ? sand : grass); blocks[idx] = (top, p.Sun); }
                    else if (gy >= surf - 4) blocks[idx] = (dirt, p.Sun);
                    else { blocks[idx] = (stone, p.Sun); double ov = p.Ore.Noise2D(gx * 0.1 + ly * 0.05, gz * 0.1); int ch = rnd.Next(100); if (ch < p.Gold && ov > 0.3) blocks[idx] = (GOLD_ID, p.Sun); else if (ch < p.Gold + p.Iron && ov > 0.1) blocks[idx] = (IRON_ID, p.Sun); else if (ch < p.Gold + p.Iron + p.Coal) blocks[idx] = (COAL_ID, p.Sun); }
                    if (isFall[lx, lz] && gy < surf && gy >= surf - 15 && gy >= p.Water && blocks[idx].id == air) blocks[idx] = (water, (byte)0);
                }
            }
            File.WriteAllBytes(file, ChunkFiles.PackRLE(blocks)); return true;
        }

        void RunGeneration(string title, GenParams p, bool deleteFirst, Label status = null)
        {
            if (status == null) status = terrainStatus;
            if (!TryGetRange(out string path, out var span)) return;
            if (p.BaseH <= p.Water && p.Amp > 0) MessageBox.Show($"База ({p.BaseH}) должна быть выше воды ({p.Water})!", "Предупреждение");
            status.Text = deleteFirst ? "Удаление старых..." : "Генерация..."; status.ForeColor = Color.Blue; Application.DoEvents();
            int deleted = 0;
            if (deleteFirst) foreach (var (cx, cy, cz) in span.Enumerate()) { string f = Path.Combine(path, ChunkFiles.RegionName(cx, cy, cz), ChunkFiles.ChunkName(cx, cy, cz)); if (File.Exists(f)) { File.Delete(f); deleted++; } }
            int created = 0, skipped = 0;
            foreach (var (cx, cy, cz) in span.Enumerate())
            {
                if (GenerateChunk(path, cx, cy, cz, p, span)) created++; else skipped++;
                if ((created + skipped) % 10 == 0) { status.Text = $"Генерация... {created} создано, {skipped} пропущено"; Application.DoEvents(); }
            }
            status.Text = $"Готово! Создано: {created:N0}, пропущено: {skipped:N0}" + (deleteFirst ? $", удалено: {deleted:N0}" : ""); status.ForeColor = Color.Green;
            UpdateWorldStatus(); UpdateMaps();
            MessageBox.Show($"{title}\n\nСоздано: {created:N0}\nПропущено: {skipped:N0}\nЯркость воздуха data={p.Sun}, вода=0\n\nКоординаты: F3/F4 из игры!", "Готово");
        }

        // ===== HANDLERS =====
        void OnGenerate(object s, EventArgs e) { if (radioFlat.Checked) GenerateFlat(); else if (radioFields.Checked) OnGenerateFields(s, e); else OnGenerateTerrain(s, e); }
        void GenerateFlat()
        {
            if (!TryGetRange(out string path, out var span)) return;
            if (blockBox.SelectedItem is not BlockEntry entry) { MessageBox.Show("Выберите блок!"); return; }
            byte data = (byte)dataBox.Value; int filled = 0;
            foreach (var (cx, cy, cz) in span.Enumerate()) { ChunkFiles.WriteFilled(path, cx, cy, cz, entry.Id, data); filled++; }
            MessageBox.Show($"Заполнено: {filled:N0}"); UpdateWorldStatus();
        }
        void OnGenerateTerrain(object s, EventArgs e) => RunGeneration("Рельеф сгенерирован", ReadParams(false, 0), false);
        void OnGenerateFields(object s, EventArgs e) { var p = ReadParams(false, 0); p.Amp = 0; RunGeneration("Поля с рудами", p, false); }
        void OnBeautifulWorld(object s, EventArgs e)
        {
            if (MessageBox.Show("КРАСИВЫЙ МИР?\nГоры, реки, озёра, водопады, снег, руды + свет.\nСуществующие чанки не тронуты!", "Красивый мир", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            RunGeneration("КРАСИВЫЙ МИР готов!", ReadParams(true, (byte)numSunLevel.Value), false);
        }
        void OnRebuildChunks(object s, EventArgs e)
        {
            if (MessageBox.Show("⚠️ ПЕРЕСОЗДАТЬ?\nВсе постройки в диапазоне будут УНИЧТОЖЕНЫ!", "Пересоздание", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            RunGeneration("Пересоздано со светом", ReadParams(false, (byte)numSunLevel.Value), true);
        }
        void OnLightChunks(object s, EventArgs e)
        {
            if (!TryGetRange(out string path, out var span)) return;
            byte sun = (byte)numSunLevel.Value;
            if (MessageBox.Show($"ОСВЕТИТЬ?\nВоздух->{sun}, Вода->0, Блоки->{sun}\nID не меняются!", "Освещение", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            terrainStatus.Text = "Освещение..."; terrainStatus.ForeColor = Color.Blue; Application.DoEvents();
            int lit = 0, skip = 0, err = 0;
            foreach (var (cx, cy, cz) in span.Enumerate())
            {
                string f = Path.Combine(path, ChunkFiles.RegionName(cx, cy, cz), ChunkFiles.ChunkName(cx, cy, cz));
                if (!File.Exists(f)) { skip++; continue; }
                try { var b = ChunkFiles.UnpackRLE(File.ReadAllBytes(f)); for (int i = 0; i < b.Length; i++) b[i] = b[i].id == WATER_ID ? (b[i].id, (byte)0) : (b[i].id, sun); File.WriteAllBytes(f, ChunkFiles.PackRLE(b)); lit++; }
                catch { err++; }
                if ((lit + skip + err) % 10 == 0) { terrainStatus.Text = $"Освещение... {lit}"; Application.DoEvents(); }
            }
            terrainStatus.Text = $"Освещено: {lit:N0}, пропущено: {skip:N0}, ошибок: {err}"; terrainStatus.ForeColor = Color.Green; UpdateWorldStatus();
            MessageBox.Show($"Освещено: {lit:N0}\nПерезайди в мир!");
        }
        void OnClear(object s, EventArgs e)
        {
            if (!TryGetRange(out string path, out var span)) return;
            int cleared = 0;
            foreach (var (cx, cy, cz) in span.Enumerate()) { string f = Path.Combine(path, ChunkFiles.RegionName(cx, cy, cz), ChunkFiles.ChunkName(cx, cy, cz)); if (File.Exists(f)) { File.Delete(f); cleared++; } }
            MessageBox.Show($"Очищено: {cleared:N0}"); UpdateWorldStatus();
        }
        void OnCopy(object s, EventArgs e) => MessageBox.Show("Копирование - в разработке");
    }
}