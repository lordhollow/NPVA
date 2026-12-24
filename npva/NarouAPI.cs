using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.IO;
using System.Net.Http;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Text.Json;
using System.Web;

namespace npva
{
    /// <summary>
    /// 小説家になろうのサイトから情報をとってくるAPI
    /// </summary>
    public class NarouAPI
    {
        /// <summary>なろうサイトのREST APIアドレス</summary>
        public string API = "https://api.syosetu.com/novelapi/api/";
        /// <summary>kasasagi(アクセス解析サイト)のベースアドレス</summary>
        public string Kasasagi = "https://kasasagi.hinaproject.com/access/daypv/ncode/";    // "(ncode)/?month=(yyyyMM)";
        /// <summary>KasasagiでユニークPv出すときのベースアドレス</summary>
        public string KasasagiUnique = "https://kasasagi.hinaproject.com/access/dayunique/ncode/";    // "(ncode)/?month=(yyyyMM)";

        public string KasasagiNew = "https://kasasagi.hinaproject.com/access/day/ncode/";    // "(ncode)/?month=(yyyyMM)";
        /// <summary>なろうREST APIのofオプション</summary>
        public string Filter = "n-t-w-l-ka-ga-gp-dp-wp-mp-qp-yp-f-imp-r-a-ah-gf-gl";
        /// <summary>リクエストに使用するUA(設定しないと結果が返ってこない）</summary>
        public string UserAgent = "NPVAnalyzer 0.01";
        /// <summary>Kasasgiが処理中で結果を得られなかったときに入っている文字列</summary>
        public string PreparingMarker = "<meta http-equiv=\"refresh\"";
        /// <summary>Kasasagiで部位別PVを出すときのベースアドレス</summary>
        public string KasasagiPartPv = "https://kasasagi.hinaproject.com/access/chapter/ncode/";   // "(ncode)/?date=(yyyy-MM-dd)";
        /// <summary>部位別PVがまだ準備されていない(昨日)のやつだ</summary>
        public string PartPvNotPreparedMarker = "<p class=\"attention\">解析対象外です。</p><!-- attention -->";
        /// <summary>キャッシュ保存フォルダ</summary>
        public readonly string CachePath = Path.Combine(Application.StartupPath, "cache/");

        /// <summary>
        /// 著者情報取得
        /// </summary>
        /// <param name="authorId">ユーザーID</param>
        /// <returns>取得結果</returns>
        public DB.Author GetAuthorInfo(string authorId)
        {
            var apiUrl = $"{API}?userid={authorId}&of={Filter}&lim=500&out=json";
            var client = new HttpClient();
            client.DefaultRequestHeaders.Add("User-Agent", UserAgent);
            var result = client.GetAsync(apiUrl);
            if (result.Result.IsSuccessStatusCode)
            {
                var contentTask = result.Result.Content.ReadAsStringAsync();
                return parseAuthorInfo(contentTask.Result, authorId);
            }
            return null;
        }

        /// <summary>
        /// なろう小説APIのJSONレスポンスを著者情報に変換する。
        /// </summary>
        private DB.Author parseAuthorInfo(string json, string authorId)
        {
            if (string.IsNullOrEmpty(json)) return null;

            var author = new DB.Author { ID = authorId };
            using (var document = JsonDocument.Parse(json))
            {
                // 先頭は総件数（allcount）、2件目以降が作品情報。
                foreach (var novel in document.RootElement.EnumerateArray().Skip(1))
                {
                    author.Titles.Add(ParseTitle(novel));
                }
            }
            return author;
        }

        private DB.Title ParseTitle(JsonElement novel)
        {
            var t = new DB.Title
            {
                ID = novel.GetProperty("ncode").GetString().Trim(),
                Name = novel.GetProperty("title").GetString().Trim(),
                Author = novel.GetProperty("writer").GetString().Trim(),

                FirstUp = DateTime.Parse(novel.GetProperty("general_firstup").GetString(), CultureInfo.InvariantCulture),
                LastUp = DateTime.Parse(novel.GetProperty("general_lastup").GetString(), CultureInfo.InvariantCulture),

                LastCheck = DateTime.Now
            };

            var score = new DB.DailyScore
            {
                Series = novel.GetProperty("general_all_no").GetInt32(),
                Size = novel.GetProperty("length").GetInt32(),
                ConversationRatio = novel.GetProperty("kaiwaritu").GetInt32(),
                Impressions = novel.GetProperty("impression_cnt").GetInt32(),
                Reviews = novel.GetProperty("review_cnt").GetInt32(),
                Votes = novel.GetProperty("all_hyoka_cnt").GetInt32(),
                VoteScore = novel.GetProperty("all_point").GetInt32(),
                Bookmarks = novel.GetProperty("fav_novel_cnt").GetInt32(),
                DailyPoint = novel.GetProperty("daily_point").GetInt32(),
                WeeklyPoint = novel.GetProperty("weekly_point").GetInt32(),
                MonthlyPoint = novel.GetProperty("monthly_point").GetInt32(),
                QuarterPoint = novel.GetProperty("quarter_point").GetInt32(),
                YearPoint = novel.GetProperty("yearly_point").GetInt32(),
                Points = novel.GetProperty("global_point").GetInt32(),

                Date = t.LastCheck.Date
            };
            DebugReport.Log(this, $"REST get info {t.ID} {t.Name}");

            t.Score.Add(score);
            return t;
        }

        /// <summary>
        /// ぶっ壊れキャッシュ(準備中の物）を削除
        /// </summary>
        /// <returns></returns>
        /// <remarks>
        /// メンテナンス用。通常はぶっ壊れキャッシュは保存もされないが、Kasasagi仕様変更でぶっ壊れ判定に失敗した後などに使う。
        /// </remarks>
        public void DeleteAllInvalidCache()
        {
            foreach (var file in Directory.GetFiles("cache"))
            {
                var txt = File.ReadAllText(file);
                if (txt.Contains(PreparingMarker))
                {
                    File.Delete(file);
                    DebugReport.Log(this, $"delete invalid cache {file}");
                }
            }
        }

        /// <summary>
        /// PCデータ取得
        /// </summary>
        /// <param name="title">作品</param>
        /// <param name="year">年</param>
        /// <param name="month">月</param>
        /// <param name="useCache">キャッシュから読んでいいか</param>
        /// <returns>Kasasgiへのアクセスを実施したらtrue</returns>
        /// <remarks>サイトへのDDOS対策のためtrueが返ってきた場合少し間をおいてから次の月/作品を確認することを推奨</remarks>
        public bool UpdatePVData(DB.Title title, int year, int month, bool useCache)
        {
            var status = $"pv {title.ID}\t{year:0000}{month:00}";
            DebugReport.AnalyzerStatus = status;

            string cacheFile;
            string apiUrl;

            bool useKasasagi = false;

            cacheFile = $"KasasagiN{title.ID}{year:0000}{month:00}.html";
            apiUrl = $"{KasasagiNew}{(title.ID).ToLower()}/?month={year:0000}{month:00}";
            cacheFile = Path.Combine(CachePath, cacheFile);

            string html = null;

            if (useCache)
            {
                if (File.Exists(cacheFile))
                {
                    html = File.ReadAllText(cacheFile);
                }
            }
            if (html == null)
            {
                useKasasagi = true;
                html = RequestKasasagi(cacheFile, apiUrl, x => x.Contains(PreparingMarker));
            }
            //パースする
            parsePvHTML2(title, year, month, html);
            #region old API

            //for (var i = 0; i < 2; i++)
            //{
            //    if (i == 0)
            //    {
            //        //通常
            //        cacheFile = $"Kasasagi{title.ID}{year:0000}{month:00}.html";
            //        apiUrl = $"{Kasasagi}{title.ID}/?month={year:0000}{month:00}";
            //    }
            //    else
            //    {
            //        //ユニーク
            //        cacheFile = $"KasasagiU{title.ID}{year:0000}{month:00}.html";
            //        apiUrl = $"{KasasagiUnique}{title.ID}/?month={year:0000}{month:00}";
            //    }
            //    cacheFile = Path.Combine(CachePath, cacheFile);

            //    string html = null;

            //    if (useCache)
            //    {
            //        if (File.Exists(cacheFile))
            //        {
            //            html = File.ReadAllText(cacheFile);
            //        }
            //    }
            //    if (html == null)
            //    {
            //        useKasasagi = true;
            //        html = RequestKasasagi(cacheFile, apiUrl, x => x.Contains(PreparingMarker));
            //    }

            //    //パースする
            //    parsePvHTML(title, html, i != 0);
            //}
            #endregion
            return useKasasagi;
        }

        /// <summary>
        /// Kasasagiにリクエスト
        /// </summary>
        /// <param name="cacheFile"></param>
        /// <param name="apiUrl"></param>
        /// <returns></returns>
        private string RequestKasasagi(string cacheFile, string apiUrl, Func<string, bool> error)
        {
            var client = new HttpClient();
            client.DefaultRequestHeaders.Add("User-Agent", UserAgent);
            var task = client.GetAsync(apiUrl);
            if (task.Result.IsSuccessStatusCode)
            {
                var contentReadTask = task.Result.Content.ReadAsStringAsync();
                var html = contentReadTask.Result;
                if (error(html))
                {
                    //この時はキャッシュ保存しない
                    DebugReport.Log(this, $"kasasagi failed {apiUrl}");
                    return "";
                }
                else
                {
                    //キャッシュ保存する。
                    //データが安定していない当月分（と3日までは先月分も）は残さないほうが運用が楽かも
                    DebugReport.Log(this, $"kasasagi succeeded {apiUrl}");
                    if (!Directory.Exists(CachePath))
                    {
                        Directory.CreateDirectory(CachePath);
                    }
                    File.WriteAllText(cacheFile, html);
                }
                return html;
            }
            else
            {
                DebugReport.Log(this, $"kasasagi {task.Result.ReasonPhrase} {apiUrl}");
            }

            return "";
        }

        /// <summary>
        /// kasasagiのスクレイピング(旧)
        /// </summary>
        /// <param name="title">作品</param>
        /// <param name="html">コンテンツ</param>
        /// <param name="isUnique">ユニークのデータか？</param>
        private void parsePvHTML(DB.Title title, string html, bool isUnique)
        {
            var regTable = new Regex("\\<table class=\"access_per_day\"\\>(.+?)\\</table\\>", RegexOptions.Singleline);
            var regDate = new Regex("(\\d+)年(\\d+)月(\\d+)日");
            var regView = new Regex("\\<td class=\"item\"\\>([\\d,]+)人?\\</td\\>.+?\\<div class=\"(pc|mobile|smp)\"", RegexOptions.Singleline);
            var matches = regTable.Matches(html);
            foreach (Match match in matches)
            {
                var dayTable = match.Groups[1].Value;
                var dm = regDate.Match(dayTable);
                if (dm.Success)
                {
                    var date = new DateTime(int.Parse(dm.Groups[1].Value), int.Parse(dm.Groups[2].Value), int.Parse(dm.Groups[3].Value));
                    var tempPv = new DB.DailyScore();
                    tempPv.Date = date;
                    var vms = regView.Matches(dayTable);
                    foreach (Match vm in vms)
                    {
                        var ns = vm.Groups[1].Value;
                        ns = ns.Replace(",", "");
                        var pv = int.Parse(ns);
                        var cls = vm.Groups[2].Value;
                        setPv(isUnique, tempPv, pv, cls);
                    }
                    //作品データにマージ
                    title.AddPageView(tempPv, isUnique);
                }
            }
        }

        /// <summary>
        /// kasasagiのスクレイピング
        /// </summary>
        /// <param name="title">作品</param>
        /// <param name="html">コンテンツ</param>
        private void parsePvHTML2(DB.Title title, int year, int month, string html)
        {
            var std = "let chart_data_allpv = ";
            var unq = "let chart_data_uni = ";
            var stdjson = "";
            var unqjson = "";
            foreach (var line in html.Split('\n'))
            {
                if (line.StartsWith(std))
                {
                    stdjson = line.Substring(std.Length);
                    stdjson = stdjson.Substring(0, stdjson.Length - 1);
                    stdjson = HttpUtility.UrlDecode(stdjson);
                    processKasasagiJson(title, year, month, stdjson, false);

                }
                else if (line.StartsWith(unq))
                {
                    unqjson = line.Substring(unq.Length);
                    unqjson = unqjson.Substring(0, unqjson.Length - 1);
                    unqjson = HttpUtility.UrlDecode(unqjson);
                    processKasasagiJson(title, year, month, unqjson, true);
                }
            }
        }

        private void processKasasagiJson(DB.Title title, int year, int month, string json, bool unique)
        {
            try
            {
                if (string.IsNullOrEmpty(json)) { return; }
                using (var doc = JsonDocument.Parse(json))
                {
                    var root = doc.RootElement;
                    for (var i = 1; i < root.GetArrayLength(); i++)
                    {
                        var obj = root[i];
                        var day = obj[0].GetString();
                        var pc = obj[2].GetInt32();
                        var sp = obj[3].GetInt32();
                        var pv = new DB.DailyScore();
                        pv.Date = new DateTime(year, month, int.Parse(day.Substring(day.IndexOf('/') + 1)));
                        if (pv.Date < DateTime.Now) //未来のデータが含まれるので除外
                        {
                            if (unique)
                            {
                                pv.PCUnique = pc;
                                pv.SmartPhoneUnique = sp;
                            }
                            else
                            {
                                pv.PC = pc;
                                pv.SmartPhone = sp;
                            }
                            title.AddPageView(pv, unique);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex.ToString());
            }
        }


        /// <summary>
        /// 1日データに値を設定
        /// </summary>
        /// <param name="isUnique"></param>
        /// <param name="tempPv"></param>
        /// <param name="pv"></param>
        /// <param name="cls"></param>
        private void setPv(bool isUnique, DB.DailyScore tempPv, int pv, string cls)
        {
            switch (cls)
            {
                case "pc":
                    if (isUnique)
                    {
                        tempPv.PCUnique = pv;
                    }
                    else
                    {
                        tempPv.PC = pv;
                    }
                    break;
                case "mobile":
                    if (isUnique)
                    {
                        tempPv.MobileUnique = pv;
                    }
                    else
                    {
                        tempPv.Mobile = pv;
                    }
                    break;
                case "smp":
                    if (isUnique)
                    {
                        tempPv.SmartPhoneUnique = pv;
                    }
                    else
                    {
                        tempPv.SmartPhone = pv;
                    }
                    break;
            }
        }

        /// <summary>
        /// 部位別PVデータ取得
        /// </summary>
        /// <param name="title">どの作品の</param>
        /// <param name="daily">いつ？</param>
        /// <remarks>
        /// ユニークが出てからしか更新されず、以降データ変動しない(と思われる）ので常にキャッシュが有効。
        /// そもそもPVがない日は取れないので、当日のScoreがないときは何もせずに帰る。
        /// </remarks>
        public bool GetPartPvData(DB.Title title, DB.DailyScore daily)
        {
            if (title == null) return false;
            if (daily == null) return false;
            var date = daily.Date;

            bool useKasasagi = false;
            var dt = date.ToString("yyyy-MM-dd");
            var url = $"{KasasagiPartPv}{title.ID}/?date={dt}";
            var cacheFile = $"KasasagiP{title.ID}{date.Year:0000}{date.Month:00}{date.Day:00}.html";
            cacheFile = Path.Combine(CachePath, cacheFile);

            string html = null;
            if (File.Exists(cacheFile))
            {
                html = File.ReadAllText(cacheFile);
            }
            if (html == null)
            {
                useKasasagi = true;
                html = RequestKasasagi(cacheFile, url, x => x.Contains(PreparingMarker) || x.Contains(PartPvNotPreparedMarker));
            }

            //パースする
            parsePartPvHTML(daily, html);

            return useKasasagi;
        }

        /// <summary>
        /// 部分別PVを解析
        /// </summary>
        /// <param name="title"></param>
        /// <param name="date"></param>
        /// <param name="html"></param>
        private void parsePartPvHTML(DB.DailyScore score, string html)
        {
            //Kasasagiの使用権変更により部位別Pvのマークアップが変更されている。
            /*
             ≪旧≫
                <tr>
                <td style="padding-left:10px;">第1部分:4人
                <div style="border:1px solid #cccccc; padding:1px; width:250px;">
                <div style="width:100%; background:#ffccff; height:4px;"></div>
                </div><br />
                </td>
            《新(いつから？)》
                <li class="chapter-graph-list__item">
                第1部分:13人
                <div style="border:1px solid #cccccc; padding:1px; width:250px;">
                <div style="width:87%; background:#ffccff; height:4px;"></div>
                </div>
                </li>
             */

            if (string.IsNullOrEmpty(html)) return;
            score.PartPv = new List<DB.PartPv>();
            score.PartPvChecked = true;
            var reg = new Regex(@">\n*第(\d+)部分:(\d+)人");

            MatchCollection ms = reg.Matches(html);
            foreach (Match m in ms)
            {
                var p = int.Parse(m.Groups[1].Value);
                var pv = int.Parse(m.Groups[2].Value);
                score.PartPv.Add(new DB.PartPv { Part = p, PageView = pv });
            }
        }
    }
}
