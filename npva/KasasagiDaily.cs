using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Web;
using npva.DB;

namespace npva
{
    // 通信を行わない日別キャッシュの読み取り・解析処理
    internal static class KasasagiDaily
    {
        internal static string FileName(Title title, int year, int month)
            => $"KasasagiN{title.ID}{year:0000}{month:00}.html";

        internal static bool TryMerge(Title title, int year, int month, string html)
        {
            if (string.IsNullOrWhiteSpace(html)) return false;
            try
            {
                // どちらかが壊れていた場合も、その月の既存データを変更しない。
                var pv = Parse(html, "chart_data_allpv", year, month, false);
                var ua = Parse(html, "chart_data_uni", year, month, true);
                if (pv.Count == 0 && ua.Count == 0) return false;
                foreach (var day in pv) title.AddPageView(day, false);
                foreach (var day in ua) title.AddPageView(day, true);
                return true;
            }
            catch (Exception ex) when (ex is JsonException || ex is InvalidDataException ||
                ex is InvalidOperationException || ex is FormatException || ex is OverflowException || ex is ArgumentOutOfRangeException)
            {
                DebugReport.Log(null, $"{FileName(title, year, month)} をスキップしました。{ex.Message}");
                return false;
            }
        }

        private static List<DailyScore> Parse(string html, string name, int year, int month, bool unique)
        {
            var marker = $"let {name} = ";
            var start = html.IndexOf(marker, StringComparison.Ordinal);
            if (start < 0) throw new InvalidDataException($"{name} がありません。");
            start += marker.Length;
            var end = html.IndexOf('\n', start);
            var json = html.Substring(start, (end < 0 ? html.Length : end) - start).Trim().TrimEnd(';');
            if (!json.StartsWith("[", StringComparison.Ordinal)) json = HttpUtility.UrlDecode(json);

            var days = new List<DailyScore>();
            using (var doc = JsonDocument.Parse(json))
            {
                var rows = doc.RootElement;
                if (rows.GetArrayLength() == 0) throw new InvalidDataException("ヘッダーがありません。");
                var header = rows[0].EnumerateArray().Skip(2).Select(x => x.GetString()).ToArray();
                var pc = Array.IndexOf(header, "パソコン");
                var sp = Array.IndexOf(header, "スマートフォン");
                var mobile = Array.IndexOf(header, "フィーチャーフォン");
                var app = Array.IndexOf(header, "公式アプリ");
                if (pc < 0 || sp < 0 || header.Length != 2 + (mobile >= 0 ? 1 : 0) + (app >= 0 ? 1 : 0))
                    throw new InvalidDataException("端末の列構成が不明です。");

                var dates = new HashSet<DateTime>();
                foreach (var row in rows.EnumerateArray().Skip(1))
                {
                    if (row.GetArrayLength() != header.Length + 2)
                        throw new InvalidDataException("端末の列数が一致しません。");
                    var parts = row[0].GetString()?.Split('/');
                    if (parts == null || parts.Length != 2 || int.Parse(parts[0]) != month)
                        throw new InvalidDataException("日付が不正です。");
                    var date = new DateTime(year, month, int.Parse(parts[1]));
                    if (!dates.Add(date)) throw new InvalidDataException("日付が重複しています。");
                    if (date > DateTime.Today) continue;
                    var score = new DailyScore { Date = date };
                    int Value(int index)
                    {
                        if (index < 0) return 0;
                        var value = row[index + 2].GetInt32();
                        if (value < 0) throw new InvalidDataException("アクセス数が負数です。");
                        return value;
                    }
                    if (unique)
                    {
                        score.PCUnique = Value(pc);
                        score.SmartPhoneUnique = Value(sp);
                        score.MobileUnique = Value(mobile);
                        score.AppUnique = Value(app);
                    }
                    else
                    {
                        score.PC = Value(pc);
                        score.SmartPhone = Value(sp);
                        score.Mobile = Value(mobile);
                        score.App = Value(app);
                    }
                    days.Add(score);
                }
            }
            return days;
        }
    }
}
