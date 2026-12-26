using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace npva
{
    /// <summary>
    /// メインウィンドウ
    /// </summary>
    /// <remarks>
    /// ツールバーのアイコンは28x28を使ったよ
    /// </remarks>
    public partial class NPVAMain : Form
    {
        //アナライザ
        private Analyzer analyzer;
        //Analyzerカレントのクローン
        private DB.Author current;

        /// <summary>
        /// チャートタブ(非表示の時一時的にここに避難する)
        /// </summary>
        TabPage chartTab = null;

        /// <summary>
        /// 部分別タブ(非表示の時一時的にここに避難する)
        /// </summary>
        TabPage partTab = null;

        public NPVAMain()
        {
            InitializeComponent();
            dlvTitleInfo.ScoreDataUpdated += DlvTitleInfo_ScoreDataUpdated;
        }

        /// <summary>
        /// ロード時処理
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void NPVAMain_Load(object sender, EventArgs e)
        {
            //初期状態で表示されないタブ
            RemoveChartTab();
            RemovePartTab();

            //アナライザー
            analyzer = new Analyzer();
            analyzer.AnalyzingStart += Analyzer_AnalyzingStart;
            analyzer.AnalyzingEnd += Analyzer_AnalyzingEnd;

            //ソートオブジェクトの準備
            cmbSortType.Items.AddRange(SortOrderEntry.CreateEntries().ToArray());
            cmbSortType.SelectedIndex = 0;
            cmbSortType.SelectedIndexChanged += (s, a) => updateList();

            //チャートコンストラクタの準備
            cmbChartType.Items.AddRange(Chart.ChartConstructor.CreateConstactors().ToArray());
            if (cmbChartType.Items.Count > 0) cmbChartType.SelectedIndex = 0;
            cmbChartType.SelectedIndexChanged += (s, a) => redrawChart();

            //部位別PVアナライザの準備
            cmbPPVAnalyzer.Items.AddRange(PartialPVAnalyzer.CreatePartialPVAnalyzers().ToArray());
            if (cmbPPVAnalyzer.Items.Count > 0) cmbPPVAnalyzer.SelectedIndex = 0;

            //IDリスト
            foreach (var aid in analyzer.StoredAuthorInfo)
            {
                cmbUserId.Items.Add(aid);
            }

            //ユーザーの初期表示
            dlvTitleInfo.AuthorSummaryPvSums = Properties.Settings.Default.AuthorSummaryPvLength;
            var defaultAuthor = Properties.Settings.Default.StartupAuthor;
            if (analyzer.StoredAuthorInfo.Contains(defaultAuthor))
            {
                cmbUserId.Text = defaultAuthor;
                analyzer.Load(defaultAuthor);
                updateList();
            }

            //設定変更時イベント
            Properties.Settings.Default.SettingsSaving += Default_SettingsSaving;
        }

        /// <summary>
        /// 設定を変更したときの処理
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void Default_SettingsSaving(object sender, CancelEventArgs e)
        {
            //著者情報の設定
            //dlvTitleInfo.AuthorSummaryDiffDays = (no prefference)
            dlvTitleInfo.AuthorSummaryPvSums = Properties.Settings.Default.AuthorSummaryPvLength;
            // チャートコンストラクタを再生成
            cmbChartType.Items.Clear();
            cmbChartType.Items.AddRange(Chart.ChartConstructor.CreateConstactors().ToArray());
            if (cmbChartType.Items.Count > 0) cmbChartType.SelectedIndex = 0;
            //部位別PVアナライザの再生成
            cmbPPVAnalyzer.Items.Clear();
            cmbPPVAnalyzer.Items.AddRange(PartialPVAnalyzer.CreatePartialPVAnalyzers().ToArray());
            if (cmbPPVAnalyzer.Items.Count > 0) cmbPPVAnalyzer.SelectedIndex = 0;
        }

        /// <summary>
        /// Analyzerの分析開始イベントハンドラ（分析開始するメニューを無効化）
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void Analyzer_AnalyzingStart(object sender, EventArgs e)
        {
            SetCommandEnable(false);
        }

        /// <summary>
        /// Analyzerの分析終了イベントハンドラ（分析開始するメニューを有効化）
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void Analyzer_AnalyzingEnd(object sender, EventArgs e)
        {
            SetCommandEnable(true);
        }

        /// <summary>
        /// 分析開始するメニューの有効/無効設定
        /// </summary>
        /// <param name="enable"></param>
        private void SetCommandEnable(bool enable)
        {
            if (InvokeRequired)
            {
                Invoke((MethodInvoker)(() => SetCommandEnable(enable)));
            }
            else
            {
                lblStatus.Text = enable ? "待機中" : "更新中";
                btnUpdate.Enabled = enable;
                cmbUserId.Enabled = enable;
                cmdPVReparse.Enabled = enable;
                cmdUpdateAllStoredUser.Enabled = enable;
                cmdUpdatePPV.Enabled = enable;
            }
        }

        /// <summary>
        /// 作品一覧更新
        /// </summary>
        private void updateList()
        {
            lstTitles.Items.Clear();
            current = analyzer.Current;

            if (current == null) return;
            var order = cmbSortType.SelectedItem as SortOrderEntry;
            if (order == null) order = new SortOrderEntry();

            foreach (var title in order.Order(current.Titles))
            {
                var item = new TitleListEntry(title, order.TitlePicker(title));
                lstTitles.Items.Add(item);
            }
            lblAuthor.Text = current.Name;
            ShowUser();
        }

        /// <summary>
        /// グラフ変更
        /// </summary>
        private void redrawChart()
        {
            chartDrawer.Arrange(cmbChartType.SelectedItem as Chart.ChartConstructor);
        }

        /// <summary>
        /// 作品詳細表示
        /// </summary>
        /// <param name="title"></param>
        private void ShowTitle(DB.Title title)
        {
            if (title == null)
            {
                lblTitle.Text = "タイトルがぬるぽ";
                return;
            }

            var score = title.LatestScore;

            lblTitle.Text = $"{title.Name} [{title.Author}]";
            lblUpdateInfo.Text = $"初回更新：{title.FirstUp}, 最終更新：{title.LastUp}";
            SetSummaryText($"{score.Series} 話投稿済み,  {score.Size:#,0} 文字, {score.Points:#,0} pt.");

            RestoreChartTab();
            startAnalyze(title);
            dlvTitleInfo.Arrange(title);
            chartDrawer.Arrange(title, cmbChartType.SelectedItem as Chart.ChartConstructor);
            if(title.Score.Find(x=>x.PartPvChecked)!=null)
            {
                RestorePartTab();
                var a = cmbPPVAnalyzer.SelectedItem as PartialPVAnalyzer;
                if (a != null)
                {
                    a.Analyze(title, lvPartPv);
                }
                showPartPv(title);
            }
            else
            {
                RemovePartTab();
            }
        }

        /// <summary>
        /// 著者情報表示
        /// </summary>
        private void ShowUser()
        {
            if (current == null) return;

            lblTitle.Text = $"{current.Name}({current.ID})";

            var PvSums = "全期間";
            if (dlvTitleInfo.AuthorSummaryPvSums == 0) PvSums = "当日";
            if (dlvTitleInfo.AuthorSummaryPvSums > 0) PvSums = $"{dlvTitleInfo.AuthorSummaryPvSums}日前からの";


            if (dlvTitleInfo.AuthorSummaryDiffDays > 0)
            {
                lblUpdateInfo.Text = $"{current.CheckedDate} 時点 {PvSums}Pv +{dlvTitleInfo.AuthorSummaryDiffDays}日前とのスコア差分";
            }
            else
            {
                lblUpdateInfo.Text = $"{current.CheckedDate} 時点 {PvSums}Pv + スコア";
            }
            var totalSize = current.Titles.Sum(t => t.LatestScore?.Size);
            var totalPoints = current.Titles.Sum(t => t.LatestScore?.Points);
            SetSummaryText($"{current.Titles.Count} 作投稿済み,  計 {totalSize:#,0} 文字, {totalPoints:#,0} pt."
                + Environment.NewLine + GetDatabaseSummary(current));

            RemoveChartTab();
            RemovePartTab();
            dlvTitleInfo.Arrange(current);
        }

        private void SetSummaryText(string text)
        {
            // 作者と作品の切り替え時もタブの下端は固定する。
            var oldHeight = lblSizeInfo.Height;
            lblSizeInfo.Text = text;
            var delta = lblSizeInfo.Height - oldHeight;
            if (delta != 0)
                tabInfo.SetBounds(tabInfo.Left, tabInfo.Top + delta, tabInfo.Width, tabInfo.Height - delta);
        }

        private string GetDatabaseSummary(DB.Author author)
        {
            var file = new FileInfo(Path.Combine(analyzer.StoragePath, $"{author.ID}.xml"));
            var size = file.Exists ? $"{file.Length / 1048576.0:N2} MiB" : "未保存";
            long days = 0, scores = 0, parts = 0;
            var collected = new HashSet<DateTime>();
            foreach (var title in author.Titles)
            {
                days += title.Score.Count;
                foreach (var day in title.Score)
                {
                    parts += day.PartPv.Count;
                    if (!day.HasScoreInfo) continue;
                    scores++;
                    // 同じ日に複数作品のスコアを取得しても、収集日は1日と数える。
                    collected.Add(day.Date.Date);
                }
            }

            var summary = $"DB v{author.Version}   {size}   日別 {days:N0}件   スコア {scores:N0}件   部位別 {parts:N0}件";
            if (collected.Count == 0)
                return summary + Environment.NewLine + "スコア収集期間  記録なし   収集率  ―";

            var first = collected.Min();
            var last = collected.Max();
            var span = (last - first).Days + 1;
            return summary + Environment.NewLine
                + $"スコア収集期間  {first:yyyy/MM/dd} ～ {last:yyyy/MM/dd}   収集率  {100.0 * collected.Count / span:F2}%（{collected.Count:N0} / {span:N0}日）";
        }

        /// <summary>
        /// 作品データ取得(チャートの右にあるやつ）
        /// </summary>
        /// <param name="title"></param>
        private void startAnalyze(DB.Title title)
        {
            lvAnalyzed.Items.Clear();
            lvAnalyzed.Items.AddRange(analyzer.AnalyzeTitle(title).Select(x =>
            {
                var dt = new ListViewItem(x.ItemName);
                dt.SubItems.Add(x.Value);
                dt.SubItems.Add(x.MarkedDate);
                if (string.IsNullOrEmpty(x.Value))
                {
                    dt.BackColor = Color.SkyBlue;
                }
                return dt;

            }).ToArray());
            lvAnalyzed.Visible = true;
        }

        /// <summary>
        /// 部分別PV表示
        /// </summary>
        /// <param name="title"></param>
        private void showPartPv(DB.Title title)
        {
        }

        /// <summary>
        /// チャートタブ非表示
        /// </summary>
        private void RemoveChartTab()
        {
            if (chartTab == null)
            {
                chartTab = tpChart;
                tabInfo.TabPages.Remove(chartTab);
            }

        }
        /// <summary>
        /// チャートタブ表示
        /// </summary>
        private void RestoreChartTab()
        {
            if (chartTab != null)
            {
                tabInfo.TabPages.Add(chartTab);
                chartTab = null;
            }
        }

        /// <summary>
        /// 部分別タブ非表示
        /// </summary>
        private void RemovePartTab()
        {
            if (partTab == null)
            {
                partTab = tpPart;
                tabInfo.TabPages.Remove(partTab);
            }
        }

        /// <summary>
        /// 部分別タブ表示
        /// </summary>
        private void RestorePartTab()
        {
            if (partTab != null)
            {
                tabInfo.TabPages.Add(partTab);
                partTab = null;
            }
        }

        #region UI操作イベント

        /// <summary>
        /// 更新ボタン押した
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private async void btnUpdate_Click(object sender, EventArgs e)
        {
            var id = cmbUserId.Text;
            await analyzer.UpdateBasicInfoAsync(id);
            analyzer.Save();
            updateList();
        }

        /// <summary>
        /// 作品リスト押した
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void lstTitles_SelectedIndexChanged(object sender, EventArgs e)
        {
            var entry = lstTitles.SelectedItem as TitleListEntry;
            if (entry != null)
            {
                var title = entry.Title;
                if (title != null)
                {
                    ShowTitle(title);
                }
                else
                {
                    ShowUser();
                }
            }
        }

        /// <summary>
        /// 著者選択代えた
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void cmbUserId_SelectedIndexChanged(object sender, EventArgs e)
        {
            analyzer.Load(cmbUserId.Text);
            updateList();
        }

        /// <summary>
        /// 著者名ダブルクリック→著者名表示
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void lblAuthor_DoubleClick(object sender, EventArgs e)
        {
            ShowUser();
        }

        /// <summary>
        /// チャートの保存
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void btnChartSaveAs_Click(object sender, EventArgs e)
        {
            var ofd = new SaveFileDialog();
            ofd.OverwritePrompt = true;
            ofd.Filter = "PNGファイル(*.png)|*.png";
            if (ofd.ShowDialog() == DialogResult.OK)
            {
                var f = ofd.FileName;
                var conf = Properties.Settings.Default;
                if (conf.ChartSaveAsIs)
                {
                    chartDrawer.SaveImage(f);
                }
                else
                {
                    var constractor = cmbChartType.SelectedItem as Chart.ChartConstructor;
                    if (constractor != null)
                    {
                        chartDrawer.SaveImage(constractor, f, conf.ChartSaveWidth, conf.ChartSaveHeight);
                    }
                    else
                    {
                        MessageBox.Show("グラフが選択されていません");
                    }
                }
            }
        }

        /// <summary>
        /// 部位別PV分析変更
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void cmbPPVAnalyzer_SelectedIndexChanged(object sender, EventArgs e)
        {
            var t = dlvTitleInfo.ArrangedTitle;
            if (t != null)
            {
                var a = cmbPPVAnalyzer.SelectedItem as PartialPVAnalyzer;
                if (a!= null)
                {
                    a.Analyze(t, lvPartPv);
                }
            }
        }

        /// <summary>
        /// スコアデータ更新(備考書き換え）：UIは変更済みなのでアナライザの持ってるデータを書き換える。
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void DlvTitleInfo_ScoreDataUpdated(object sender, ScoreDataUpdateEventArgs e)
        {
            var entry = lstTitles.SelectedItem as TitleListEntry;
            if (entry != null)
            {
                var title = entry.Title;
                if (analyzer != null)
                {
                    analyzer.Edit(title.ID, e.Date.Date, e.EventString);
                }
            }
        }

        #endregion

        #region ツールバーボタン

        LogForm logForm;

        /// <summary>
        /// ログウィンドウ表示
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void cmdViewLog_Click(object sender, EventArgs e)
        {
            if (logForm == null)
            {
                logForm = new LogForm();
                logForm.FormClosed += (s, a) => logForm = null;
                logForm.Show();
            }
            logForm.Activate();
        }

        /// <summary>
        /// エクスポート
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void cmdExport_Click(object sender, EventArgs e)
        {
            if (current != null)
            {
                var exporter = new ExportForm();
                exporter.Arrange(current);
                exporter.ShowDialog();
            }
        }

        /// <summary>
        /// 全ユーザーデータ更新
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private async void cmdUpdateAllStoredUser_Click(object sender, EventArgs e)
        {
            await analyzer.UpdateAllStoredUserAsync();
            updateList();
        }

        /// <summary>
        /// PVデータリパース
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private async void cmdPVReparse_Click(object sender, EventArgs e)
        {
            await analyzer.GetPVDataAsync(true);
            analyzer.Save();
            updateList();
        }

        /// <summary>
        /// 部分別PV取得
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private async void cmdUpdatePPV_Click(object sender, EventArgs e)
        {
            var t = dlvTitleInfo.ArrangedTitle;
            if (t != null)
            {
                t = analyzer.getOriginalTitle(t);
                await analyzer.AnalyzePartPvAsync(t, true);
                analyzer.Save();
                updateList();
            }
        }

        /// <summary>
        /// 設定
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void cmdPref_Click(object sender, EventArgs e)
        {
            using (var dlg = new ConfigulationForm())
            {
                dlg.Authors = analyzer.StoredAuthorInfo.ToArray();
                if (current != null && btnUpdate.Enabled)
                {
                    dlg.RecalculateCachedPv = async () =>
                    {
                        var result = await analyzer.RecalculateCachedPvAsync();
                        updateList();
                        return result;
                    };
                }
                dlg.ShowDialog(this);
            }
        }

        #endregion

        #region コンテキストメニュー

        /// <summary>
        /// 詳細ビュー用・表示前
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void cmenuDetailList_Opening(object sender, CancelEventArgs e)
        {
            //作品/日付単一選択でなければ部位別PV表示は非表示
            if ((dlvTitleInfo.ArrangedTitle != null) && (dlvTitleInfo.SelectedDayScore == null))
            {
                e.Cancel = true;
            }
        }

        /// <summary>
        /// 部分別PV表示
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void cmenuBrowsePartPv_Click(object sender, EventArgs e)
        {
            var t = dlvTitleInfo.ArrangedTitle;

            var d = dlvTitleInfo.SelectedDayScore;
            if ((t != null) && (d != null))
            {
                var day = d.Date.ToString("yyyy-MM-dd");
                var url = $"https://kasasagi.hinaproject.com/access/chapter/ncode/{t.ID}/?date={day}";
                System.Diagnostics.Process.Start(url);
            }
        }


        #endregion

    }
}
