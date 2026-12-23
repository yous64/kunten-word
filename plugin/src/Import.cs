// 取り込み: 白文と書き下し文から、返り点・送り仮名・読み仮名の付いた文字列を作る。Wordにも外部のサービスにも触れない。
// 考え方: 白文の字を前から見て「今読む」「後で読む（積んでおく）」「読まない」のどれかを選び、書き下し文を先頭から最後まで
// ちょうど読み切る組み合わせのうち、無理の少ないものを探す。後で読む字は、最後に積んだものから順に読む（返り点で書ける順だけになる）。
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Kunten
{
    public static class Importer
    {
        public sealed class Result
        {
            public string Text = "";
            public readonly List<string> Notes = new List<string>();      // 人が確かめる所
            public bool SameOrder;                                        // 返り点どおりに読んだ順が、書き下し文の順と同じか
            public int Kaeri, Okuri, Yomi;
        }

        /// <summary>白文の1字と、付けるもの。</summary>
        sealed class Glyph
        {
            public string Text, Before = "", After = "", Extra = "";      // Extra は注番号
            public string Label = "", Yomi = "", Okuri = "", Left = "", Tail = "", Mark = "";      // Left は再読文字の2度目、Tail は閉じ括弧の後の仮名
            public int Key;
            public bool Bar;                                              // 次の字と合符でつなぐ
        }

        /// <summary>書き下し文の1字。漢字なら Key、仮名なら Kana を持つ。Gap はこの字の前にある句読点と括弧。</summary>
        sealed class Token { public int Key; public char Kana; public string Text = "", Ruby = "", Gap = ""; }

        // ---- 入口 ----

        public static Result Convert(string plain, string read)
        {
            plain = Clean(plain); read = Clean(read);
            string[] a = Lines(plain), b = Lines(read);
            if (a.Length > 1 && a.Length == b.Length)
            {
                // 段落の数が同じなら、段落ごとに対応させる（詩など）
                var all = new Result { SameOrder = true };
                var texts = new List<string>();
                for (int i = 0; i < a.Length; i++)
                {
                    var r = One(a[i], b[i]);
                    texts.Add(r.Text); all.Notes.AddRange(r.Notes); all.SameOrder &= r.SameOrder;
                    all.Kaeri += r.Kaeri; all.Okuri += r.Okuri; all.Yomi += r.Yomi;
                }
                all.Text = string.Join("\r", texts.ToArray());
                return all;
            }
            return One(string.Join("\r", a), string.Join("", b));
        }

        /// <summary>選んである文章を、白文（仮名のない行）と書き下し文（仮名のある行）に分ける。</summary>
        public static void Divide(string text, out string plain, out string read)
        {
            var a = new List<string>(); var b = new List<string>();
            foreach (var line in Lines(Clean(text))) if (line.Trim() != "") (line.Any(Rules.IsKana) ? b : a).Add(line.Trim());
            plain = string.Join("\r\n", a.ToArray()); read = string.Join("\r\n", b.ToArray());
        }

        static string[] Lines(string s) { return s.Split(new[] { '\r' }, StringSplitOptions.RemoveEmptyEntries); }

        static Result One(string plain, string read)
        {
            var result = new Result();
            var g = Glyphs(plain, result.Notes);
            string tail;
            var t = Tokens(read, out tail);
            if (g.Count == 0) { result.Notes.Add("白文に漢字がありません。"); return result; }
            if (t.Count == 0)
            {
                foreach (var x in g) result.Text += x.Before + x.Text + x.Extra + x.After;
                result.Notes.Add("書き下し文がないので、返り点と仮名を決められません。");
                return result;
            }
            var search = new Search(g, t);
            var path = search.Run();
            int bad = path == null ? g.Count : path.Count(s => s.Guess || s.Act == Act.Drop && t[s.From].Text != "々" || s.Act == Act.Skip && Silent.IndexOf(g[s.G].Text) < 0);
            if (bad > 1 && bad * 3 > g.Count || path == null)
            {
                // 無理に作っても使えないので、合わない字を知らせて終わる
                string more = string.Concat(t.Where(x => x.Key != 0 && x.Text != "々" && !g.Any(y => y.Key == x.Key)).Select(x => x.Text).Distinct().Take(12).ToArray());
                result.Notes.Add("白文と書き下し文の対応がとれませんでした。同じ範囲の文かを確かめてください。" + (more == "" ? "" : "書き下し文にだけある漢字： " + more));
                return result;
            }
            Build(g, t, tail, path, result);
            return result;
        }

        // ---- 文字の整理 ----

        const string From = "，､．｡：；？！“”‘’｢｣･()", To = "、、。。、、。。「」『』「」・（）";

        static string Clean(string s)
        {
            s = (s ?? "").Replace("\r\n", "\r").Replace('\n', '\r').Replace('\v', '\r');
            var b = new StringBuilder();
            foreach (char c in s)
            {
                int k = From.IndexOf(c);
                b.Append(k >= 0 ? To[k] : c);
            }
            return b.ToString();
        }

        static bool Kuto(char c) { return c == '、' || c == '。' || c == '・'; }
        static bool Close(char c) { return "」』）】〕〉》］｝".IndexOf(c) >= 0; }

        static readonly Dictionary<int, int> New = Pairs();
        static Dictionary<int, int> Pairs()
        {
            // 旧字体・異体字 → 新字体。対応をとるときだけ使い、出す字は白文のまま変えない
            const string p = "亞亜惡悪壓圧圍囲醫医爲為壹壱隱隠榮栄營営衞衛驛駅圓円鹽塩緣縁艷艶應応歐欧毆殴櫻桜奧奥橫横溫温穩穏假仮價価畫画會会壞壊懷懐繪絵擴拡殼殻覺覚學学嶽岳樂楽渴渇鐮鎌勸勧卷巻寬寛歡歓罐缶觀観閒間關関陷陥顏顔歸帰氣気龜亀僞偽戲戯犧犠舊旧據拠擧挙舉挙虛虚峽峡挾挟敎教强強狹狭鄕郷曉暁區区驅駆勳勲薰薫羣群徑径惠恵溪渓經経繼継莖茎螢蛍輕軽鷄鶏藝芸擊撃缺欠儉倹劍剣圈圏檢検權権獻献縣県險険顯顕驗験嚴厳效効廣広恆恒鑛鉱號号國国黑黒濟済碎砕齋斎劑剤册冊雜雑參参慘惨棧桟蠶蚕贊賛殘残絲糸齒歯兒児辭辞濕湿實実舍舎寫写釋釈壽寿收収從従澁渋獸獣縱縦肅粛處処緖緒敍叙敘叙奬奨將将燒焼稱称證証乘乗剩剰壤壌孃嬢條条淨浄狀状疊畳穰穣讓譲釀醸囑嘱觸触寢寝愼慎晉晋眞真盡尽圖図粹粋醉酔隨随髓髄數数樞枢瀨瀬淸清聲声靜静齊斉攝摂竊窃專専戰戦淺浅潛潜纖繊踐践錢銭禪禅曾曽雙双壯壮搜捜插挿爭争總総聰聡莊荘裝装騷騒增増藏蔵臟臓卽即屬属續続墮堕體体軆体對対帶帯滯滞臺台瀧滝擇択澤沢單単擔担膽胆團団彈弾斷断癡痴遲遅晝昼蟲虫鑄鋳廳庁聽聴鎭鎮遞逓鐵鉄轉転點点傳伝黨党盜盗燈灯當当德徳獨独讀読屆届繩縄貳弐姙妊粘黏惱悩腦脳霸覇廢廃拜拝賣売麥麦發発髮髪拔抜蠻蛮祕秘濱浜甁瓶拂払佛仏竝並變変邊辺辨弁瓣弁辯弁舖舗穗穂寶宝豐豊沒没飜翻槇槙萬万滿満默黙彌弥譯訳藥薬與与豫予餘余譽誉搖揺樣様謠謡來来賴頼亂乱覽覧隆隆龍竜兩両獵猟壘塁綠緑勵励禮礼隸隷靈霊齡齢戀恋爐炉勞労樓楼郞郎祿禄錄録灣湾歲歳曆暦歷歴內内吳呉吿告冰氷况況决決冲沖减減凉涼敕勅歎嘆疎疏飮飲靑青黃黄鬪闘鬭闘烟煙裡裏嶋島嶌島峯峰畧略棊棋耻恥踪蹤无無扵於弃棄讐讎游遊慚慙鴈雁鵝鵞杰傑懽歓讃讚兇凶隣鄰遥遙瑶瑤巖巌濶闊隄堤羈羇寔実迹跡蹟跡踰逾喩喻暎映甞嘗嚮向旁傍窗窓囘回廻回箇個个個尓爾說説悅悦稅税銳鋭閱閲脫脱冐冒姬姫旣既槪概步歩每毎淚涙眾衆絕絶彥彦產産戶戸晚晩瘦痩麵麺鷗鴎塡填剝剥頰頬餠餅倂併屛屏幷并蔣蒋禱祷尙尚冝宜刄刃埀垂壻婿妒妬娛娯屢屡聯連崧嵩嵗歳愽博牀床疋匹盌椀秊年笋筍蘓蘇衹祇觧解譌訛躰体迴回逈迥醼宴隂陰雞鶏鼇鰲敺駆欵款涖莅煇輝廸迪";
            var d = new Dictionary<int, int>();
            for (int i = 0; i + 1 < p.Length; i += 2) if (p[i] != p[i + 1]) d[p[i]] = p[i + 1];
            return d;
        }

        static int KeyOf(string t, int i)
        {
            int c = char.ConvertToUtf32(t, i);
            if (c >= 0xF900 && c <= 0xFAFF) c = char.ConvertToUtf32(char.ConvertFromUtf32(c).Normalize(NormalizationForm.FormKC), 0);
            int n;
            return New.TryGetValue(c, out n) ? n : c;
        }

        /// <summary>白文を1字ずつに分ける。句読点と括弧は前後の字に付けておく。</summary>
        static List<Glyph> Glyphs(string s, List<string> notes)
        {
            var list = new List<Glyph>();
            string before = "", dropped = "";
            for (int i = 0; i < s.Length; i++)
            {
                int n = Rules.ParentLength(s, i);
                if (n > 0)
                {
                    int end = Rules.Scan(s, i).BodyEnd;
                    list.Add(new Glyph { Text = s.Substring(i, end - i), Key = KeyOf(s, i), Before = before });
                    before = ""; i = end - 1;
                    continue;
                }
                char c = s[i];
                var last = list.Count > 0 ? list[list.Count - 1] : null;
                if (c == '（' && last != null)      // 注番号（注１）
                {
                    int e = s.IndexOf('）', i), k = i + 1;
                    if (e > 0 && s[k] == '注') k++;
                    string digits = e > k ? Digits(s.Substring(k, e - k)) : "";
                    if (digits != "") { last.Extra += "＊" + digits; i = e; continue; }
                }
                if (c == '＊' && last != null)
                {
                    int e = i + 1;
                    while (e < s.Length && Digits(s.Substring(e, 1)) != "") e++;
                    last.Extra += "＊" + Digits(s.Substring(i + 1, e - i - 1)); i = e - 1;
                    continue;
                }
                if (Rules.IsLabel(c) && last != null && last.After == "") { last.Label += c; continue; }
                if (Rules.IsOpen(c)) { before += c; continue; }
                if (c == ' ' || c == '\t') continue;
                if (Kuto(c) || Close(c) || c == '　' || c == '\r' || c == '□')
                {
                    if (last == null) { if (c != '\r' && c != '。' && c != '、') before += c; }
                    else last.After += c;
                    continue;
                }
                dropped += c;
            }
            if (dropped != "") notes.Add("白文にあった「" + Short(dropped) + "」は、漢字ではないので除きました。");
            return list;
        }

        static string Digits(string s)
        {
            var b = new StringBuilder();
            foreach (char c in s)
            {
                if (c >= '０' && c <= '９') b.Append(c);
                else if (c >= '0' && c <= '9') b.Append((char)(c + 0xFEE0));
                else return "";
            }
            return b.ToString();
        }
        static string Short(string s) { return s.Length > 12 ? s.Substring(0, 12) + "…" : s; }

        /// <summary>書き下し文を1字ずつに分ける。漢字の直後の（かな）と《かな》は読み仮名。</summary>
        static List<Token> Tokens(string s, out string tail)
        {
            var list = new List<Token>();
            string gap = "";
            int run = 0;            // 続いている漢字の数（｜があれば、そこから）
            for (int i = 0; i < s.Length; i++)
            {
                int n = Rules.ParentLength(s, i);
                if (n > 0)
                {
                    var last = list.Count > 0 ? list[list.Count - 1] : null;
                    bool again = s[i] == '々' && last != null && last.Key != 0 && gap == "";
                    list.Add(new Token { Key = again ? last.Key : KeyOf(s, i), Text = s.Substring(i, n), Gap = gap });
                    run = gap == "" ? run + 1 : 1;
                    gap = ""; i += Rules.Scan(s, i).BodyEnd - i - 1;
                    continue;
                }
                char c = s[i];
                if ((c == '（' || c == '《') && run > 0)
                {
                    int e = s.IndexOf(c == '（' ? '）' : '》', i);
                    string ruby = e > i ? s.Substring(i + 1, e - i - 1).Replace("・", "") : "";
                    if (ruby != "" && ruby.All(Rules.IsKana)) { Ruby(list, run, Rules.ToHira(ruby), e + 1 < s.Length ? s[e + 1] : '\0'); i = e; run = 0; continue; }
                }
                if (c == '｜') { run = 0; continue; }
                if (Rules.IsKana(c)) { list.Add(new Token { Kana = Rules.ToHira(c.ToString())[0], Text = c.ToString(), Gap = gap }); gap = ""; run = 0; continue; }
                if (Kuto(c) || Close(c) || Rules.IsOpen(c)) { gap += c; run = 0; }
            }
            tail = gap;
            return list;
        }

        /// <summary>読み仮名を漢字に割り当てる。「推敲（すいこう）」のような熟語は、音読みの切れ目で1字ずつに分ける。</summary>
        static void Ruby(List<Token> list, int run, string ruby, char next)
        {
            var last = list[list.Count - 1];
            List<Stem> known;
            bool kun = Stems.TryGetValue(last.Key, out known) && known.Any(x => x.Kana.StartsWith(ruby) || ruby.StartsWith(x.Kana) && x.Kana.Length > 1)
                || Rules.IsHira(next) && "すしせさのとにをはもが、。".IndexOf(next) < 0;
            for (int k = Math.Min(run, 4); k > 1 && !kun; k--)
            {
                var parts = new List<string>();
                if (ruby.Length < k * 1.5 || !OnYomi(ruby, 0, k, parts)) continue;
                for (int i = 0; i < k; i++) list[list.Count - k + i].Ruby = parts[i];
                return;
            }
            last.Ruby = ruby;
        }

        static bool OnYomi(string s, int from, int count, List<string> parts)
        {
            if (count == 0) return from == s.Length;
            for (int len = Math.Min(4, s.Length - from); len > 0; len--)      // 長い切れ目から試す
            {
                if (!OnUnit(s.Substring(from, len))) continue;
                parts.Add(s.Substring(from, len));
                if (OnYomi(s, from + len, count - 1, parts)) return true;
                parts.RemoveAt(parts.Count - 1);
            }
            return false;
        }

        static bool OnUnit(string u)
        {
            const string glide = "やゆよゃゅょわゎゐゑ", end = "いうんくきつちふむっー";
            if (glide.IndexOf(u[0]) >= 0 && "やゆよわゐゑ".IndexOf(u[0]) < 0 || u[0] == 'ん' || u[0] == 'っ') return false;
            if (u.Length == 1) return true;
            if (u.Length == 2) return glide.IndexOf(u[1]) >= 0 || end.IndexOf(u[1]) >= 0;
            return u.Length == 3 && glide.IndexOf(u[1]) >= 0 && end.IndexOf(u[2]) >= 0;
        }

        // ---- 仮名で書かれることのある字 ----

        /// <summary>書き下し文で仮名に開かれる読み。Hide は、送り仮名として書かない部分の長さ。Show なら、その部分を読み仮名として付ける。</summary>
        class Stem { public string Kana; public int Hide; public bool Show, Back; }

        // 「不:ず,ざ.る」＝「ず」は 不、「ざる」は 不ル（点の前は字の側に隠れ、後ろは送り仮名になる）。「.る」＝ 隠れる部分がない（被ル）。「*か」＝ 読みを見せる（耶か）。「<」＝ 返って読むときの読み（前から読むのは不利）
        const string Table =
            "不弗:<ず,<ざ.る,<ざ.れ,<ざ.ら,<ざ.り;非匪:<あら.ず,<あら.ざ;無无莫毋勿罔:な.し,な.く,な.き,な.か,な.け;可:<べ.し,<べ.く,<べ.き,<べ.か,<べ.け;使令教遣俾:<し.む,<し.め;" +
            "被見:<.る,<.らる,<.れ,<.られ;所:ところ,<.る,<.らる,<.れ,<.られ;之:の,これ,ゆ.く,ゆ.き,ゆ.か,ゆ.け;是此斯茲:こ.れ,こ.の,ここ;其:そ.の,そ.れ;夫:そ.れ,*かな,か.の;彼:か.の,か.れ;" +
            "也:なり,や;焉:*これ,*いづくん,*いずくん,ここ;乎:や,か,かな;哉:かな,や,か;耶邪歟:*か,*や;与:<と,*か,*や,*とも,<より,*あづか,*くみ;於于:お.い;" +
            "而:しか.し,しか.る,しか.も,しかう,しこう,*なんぢ,*なんじ;以:もつ.て,もっ.て;自従由:<よ.り,<よ.る;自:*みづか,*みずか,*おのづか,*おのずか;者:もの,こと,*は,*ば;" +
            "為:ため,な.す,な.さ,な.し,な.せ,な.る,な.ら,な.り,な.れ,た.り,た.ら,た.る,た.れ,<.る,<.らる,<.れ,<.られ,つく.る,す.れ;" +
            "如若:<ごと,<し.か,<し.く,も.し,いか,*なんぢ,*なんじ;奈:いか;何:なん,なに,いづ,いず,ん;曷盍胡奚:なん;安:いづ,いず,*やす;悪:いづく,いずく,*にく;" +
            "豈:あ.に;孰:いづ,いず,*た.れ;誰:た.れ,*た.が;未:いま.だ;将且:まさ.に;且:か.つ,しばら;当応:まさ.に;宜:よろ.し;方正:まさ;須:すべか;猶由:な.ほ,な.お;" +
            "亦又復:ま.た;還:*ま.た;則即乃便仍:すなは.ち,すなわ.ち;輒:*すなは.ち,*すなわ.ち;唯惟只但徒特:た.だ;雖:<いへど,<いえど;蓋:けだ.し;苟:いやし;" +
            "及:およ.び,およ.ぶ,およ.ば;已:すで.に,*のみ,や.む,や.み,や.ま;既:すで.に;嘗曽:かつ.て;遂終卒竟:つひ.に,つい.に;故:ゆゑ,ゆえ,ことさら,もと;能:よ.く,あた;得:え,う.る,う.れ;欲:ほつ,ほっ;" +
            "敢:あへ,あえ;必:かなら.ず;皆:*みな;相:*あひ,*あい;甚:はなは.だ;尤最:もつと.も,もっと.も;窃私:ひそ.か;有在:あ.り,あ.る,あ.ら,あ.れ;在:*いま.す;" +
            "曰云謂言道:い.は,い.ふ,い.ひ,い.へ,い.う,い.わ,い.え;謂:おも.へ;聞:き.く,き.き,き.か,き.け;来:き.た,く.る;至:いた.る,いた.り,いた.れ;耳爾:*のみ;爾:しか,*なんぢ,*なんじ;" +
            "諸:*これ,*もろもろ;各:*おのおの;我吾余予:わ.が,わ.れ;汝女:*なんぢ,*なんじ;然:しか;抑:*そもそも;寧:むし.ろ,いづく,いずく;殆:ほとん;幾:ほとん,いく;庶:ちか,こひねが;" +
            "対:こた.へ,こた.え;凡:およ.そ;忽:たちま.ち;漸:やうや.く,ようや.く;愈:*いよいよ;益:*ますます;屢数:*しばしば;偶会適:*たまたま;頗:すこぶ.る;悉尽:ことごと.く;" +
            "俱倶共:とも.に;独:ひと.り;毎常恒:つね;久:ひさ.し;遽:にはか,にわか;縦:たと.ひ,ほしいまま;等:ら,など";
        static readonly Dictionary<int, List<Stem>> Stems = ReadTable();
        static Dictionary<int, List<Stem>> ReadTable()
        {
            var d = new Dictionary<int, List<Stem>>();
            foreach (var row in Table.Split(';'))
            {
                var kv = row.Split(':');
                foreach (char old in kv[0])
                {
                    int c = New.ContainsKey(old) ? New[old] : old;
                    if (!d.ContainsKey(c)) d[c] = new List<Stem>();
                    foreach (var w in kv[1].Split(','))
                    {
                        string k = w.TrimStart('*', '<');
                        int dot = k.IndexOf('.');
                        d[c].Add(new Stem { Kana = k.Replace(".", ""), Hide = dot < 0 ? k.Length : dot, Show = w[0] == '*', Back = w[0] == '<' });
                    }
                }
            }
            return d;
        }

        /// <summary>再読文字の2度目の読みと、1度目の読みに続く送り仮名（これがあれば再読と見る）。</summary>
        sealed class Twice { public List<Stem> Second; public string[] After; }
        static readonly Dictionary<int, Twice> Reread = ReadTwice("未:ず,ざ:だ;将且:.す,.する,.せ:に;当応:べ:に;宜:べ:しく;須:べ:らく;猶由:ごと:ほ,お;盍:ざ,ず:ぞ");
        static Dictionary<int, Twice> ReadTwice(string table)
        {
            var d = new Dictionary<int, Twice>();
            foreach (var row in table.Split(';'))
            {
                var v = row.Split(':');
                foreach (char c in v[0])
                    d[c] = new Twice { After = v[2].Split(','), Second = v[1].Split(',').Select(w => new Stem { Kana = w.TrimStart('.'), Hide = w[0] == '.' ? 0 : w.Length }).ToList() };
            }
            return d;
        }

        // 2字以上で1つの読みになる語。「/」は字の切れ目、「*」は読みを見せる印。最後の字の後に続く仮名は送り仮名になる
        static readonly Dictionary<string, Stem[][]> Words = ReadWords("所以:*ゆ/*ゑん|*ゆ/*えん;所謂:*いは/*ゆる|*いわ/*ゆる;以為:*おも/;如何:*いか/*ん;奈何:*いか/*ん;若何:*いか/*ん;何如:*いか/*ん;而已:/のみ;云爾:/*のみ;嗚呼:*あ/*あ;於乎:*あ/*あ;聞説:*きく/*ならく;就中:*なかん/*づく");
        static Dictionary<string, Stem[][]> ReadWords(string table)
        {
            var d = new Dictionary<string, Stem[][]>();
            foreach (var row in table.Split(';'))
            {
                var kv = row.Split(':');
                d[kv[0]] = kv[1].Split('|').Select(one => one.Split('/').Select(w => new Stem { Kana = w.TrimStart('*'), Hide = w.TrimStart('*').Length, Show = w.StartsWith("*") }).ToArray()).ToArray();
            }
            return d;
        }

        // 読まないことのある字。文の終わりに付く字は、句読点の前に置く
        const string Silent = "而於于乎矣焉兮也哉", Final = "矣焉兮也乎哉耶歟";

        // ---- 対応を探す ----

        enum Act { Read, Second, Okuri, Skip, Push, Drop }

        sealed class State
        {
            public int I, P, Stack; public double Cost;      // 白文の位置、書き下し文の位置、積んである字
            public State Prev; public Act Act; public int G, From; public Stem Stem; public bool Guess;
        }
        struct Node { public int Parent, Start, Len, Done, Limit; public bool Second; }      // Limit は、書き下し文のどこまでに読み始めなければならないか

        sealed class Search
        {
            readonly List<Glyph> g; readonly List<Token> t;
            readonly List<Node> nodes = new List<Node>();
            readonly Dictionary<long, int> known = new Dictionary<long, int>();
            readonly Dictionary<int, int> lastRead = new Dictionary<int, int>();      // 漢字 → 書き下し文で最後に出る位置
            readonly HashSet<int> inPlain = new HashSet<int>();
            readonly HashSet<long> joined = new HashSet<long>();                      // 書き下し文で続けて出る漢字の組
            readonly bool stops;                                                      // 白文に句点があるか
            readonly Dictionary<int, List<int>> places = new Dictionary<int, List<int>>();      // 漢字 → 書き下し文で出る位置
            readonly double[] rest;                                                   // 白文のここから先に、少なくともかかる費用
            Dictionary<long, State>[] layers;

            public Search(List<Glyph> g, List<Token> t)
            {
                this.g = g; this.t = t;
                int before = 0;
                for (int i = 0; i < t.Count; i++)
                {
                    if (t[i].Key == 0) continue;
                    lastRead[t[i].Key] = i;
                    if (!places.ContainsKey(t[i].Key)) places[t[i].Key] = new List<int>();
                    places[t[i].Key].Add(i);
                    if (before != 0) joined.Add(Pair(before, t[i].Key));
                    before = t[i].Key;
                }
                foreach (var x in g) { inPlain.Add(x.Key); stops |= x.After.IndexOf('。') >= 0; }
                nodes.Add(new Node { Limit = t.Count });
                rest = new double[g.Count + 1];
                for (int i = g.Count - 1; i >= 0; i--) rest[i] = rest[i + 1] + (lastRead.ContainsKey(g[i].Key) ? 0 : IsSilent(g[i].Key) ? .5 : Stems.ContainsKey(g[i].Key) ? .7 : 6);
            }

            static bool IsSilent(int key) { return key < 0x10000 && Silent.IndexOf((char)key) >= 0; }

            /// <summary>この先に少なくともかかる費用も入れた、残す順。積んだ字をもう読めない道は後ろへ回す。</summary>
            double Rank(State s) { return s.Cost + rest[s.I] + (s.P > nodes[s.Stack].Limit ? 8 : 0); }

            public List<State> Run()
            {
                State best = null;
                foreach (int width in new[] { 200, 1000 })
                {
                    layers = new Dictionary<long, State>[g.Count + t.Count + 1];
                    for (int i = 0; i < layers.Length; i++) layers[i] = new Dictionary<long, State>();
                    layers[0][0] = new State();
                    for (int i = 0; i < layers.Length - 1; i++)
                    {
                        IEnumerable<State> now = layers[i].Values;
                        if (layers[i].Count > width)
                        {
                            // 白文の位置ごとに見込みのよいものを残す。全体で並べると、返りの深い道が途中で捨てられる
                            double low = now.Min(s => Rank(s)) + 8;
                            now = now.GroupBy(s => s.I).SelectMany(q => q.OrderBy(s => Rank(s)).Take(width / 10)).Where(s => Rank(s) < low);
                        }
                        foreach (var s in now.ToArray()) Next(s);
                        layers[i] = null;
                    }
                    State end;
                    if (!layers[layers.Length - 1].TryGetValue(Id(g.Count, 0), out end)) continue;
                    if (best == null || end.Cost < best.Cost) best = end;
                    if (!Rough(best)) break;      // 無理のない答えなら、広く探し直さない
                }
                if (best == null) return null;
                var path = new List<State>();
                for (; best.Prev != null; best = best.Prev) path.Add(best);
                path.Reverse();
                return path;
            }

            static bool Rough(State s)
            {
                for (; s.Prev != null; s = s.Prev) if (s.Cost - s.Prev.Cost > 3) return true;
                return false;
            }

            static long Pair(int a, int b) { return a * (1L << 32) + b; }
            static long Id(int i, int stack) { return stack * (1L << 20) + i; }

            void Add(State from, int i, int p, int stack, double cost, Act act, int glyph, int token, Stem stem = null, bool guess = false)
            {
                var layer = layers[i + p];
                double c = from.Cost + cost;
                // 文をまたいで返ることはない（白文に句点がなければ、書き下し文の句点で見る）
                if (!stops && stack != 0 && p > from.P && p < t.Count && t[p].Gap.IndexOf('。') >= 0) c += 3;
                State old;
                if (layer.TryGetValue(Id(i, stack), out old) && old.Cost <= c) return;
                layer[Id(i, stack)] = new State { I = i, P = p, Stack = stack, Cost = c, Prev = from, Act = act, G = glyph, From = token, Stem = stem, Guess = guess };
            }

            int Put(int parent, int start, int len, int done, bool second)
            {
                long key = (((parent * (1L << 15) + start) * 16 + len) * 16 + done) * 2 + (second ? 1 : 0);
                int id;
                if (known.TryGetValue(key, out id)) return id;
                // 先に積んだ字より前に読むので、その字より前に出ていなければならない
                int limit = nodes[parent].Limit, at;
                List<int> where;
                if (done == 0 && !Stems.ContainsKey(g[start].Key) && places.TryGetValue(g[start].Key, out where) && (at = where.FindLastIndex(x => x < limit)) >= 0) limit = where[at];
                nodes.Add(new Node { Parent = parent, Start = start, Len = len, Done = done, Second = second, Limit = limit });
                return known[key] = nodes.Count - 1;
            }

            bool Match(int p, string kana)
            {
                if (p + kana.Length > t.Count) return false;
                // 「必ず」の「ず」、「其の」の「の」などは、不や之の読みではない
                if (p > 0 && t[p].Gap == "" && (t[p - 1].Key == '必' && t[p].Kana == 'ず' || t[p].Kana == 'の' && "其此是彼斯夫".IndexOf(t[p - 1].Text) >= 0)) return false;
                for (int k = 0; k < kana.Length; k++) if (t[p + k].Key != 0 || t[p + k].Kana != kana[k] || k > 0 && t[p + k].Gap != "") return false;
                return true;
            }

            void Next(State s)
            {
                int i = s.I, p = s.P, n = t.Count;
                var top = nodes[s.Stack];
                bool wait = s.Stack > 0;
                if (p < n && t[p].Key == 0)
                {
                    // 送り仮名: 直前に読んだ字に付ける
                    string gap = t[p].Gap;
                    double c = gap == "" ? "かや".IndexOf(t[p].Kana) >= 0 ? .2 : .02 : gap.Any(Close) && Match(p, "と") ? .1 : gap.Any(Close) ? .3 : 2;
                    if (s.Prev == null) c = 3;
                    Add(s, i, p + 1, s.Stack, c, Act.Okuri, -1, p);
                }
                if (p < n && t[p].Key != 0) Add(s, i, p + 1, s.Stack, t[p].Text == "々" ? 1 : 8, Act.Drop, -1, p);      // 白文にない漢字
                if (wait && top.Done > 0)
                {
                    // 合符でつないだ語の途中。続きの字だけを読む
                    int done = top.Done + 1;
                    Read(s, top.Start + top.Done, i, p, done == top.Len ? top.Parent : Put(top.Parent, top.Start, top.Len, done, false), 0, Act.Read, null);
                    return;
                }
                if (wait)
                {
                    double far = .01 * (i - top.Start);
                    if (top.Second) Read(s, top.Start, i, p, top.Parent, far, Act.Second, Reread[g[top.Start].Key].Second);
                    else
                    {
                        Read(s, top.Start, i, p, top.Len == 1 ? top.Parent : Put(top.Parent, top.Start, top.Len, 1, false), far + OnceCost(g[top.Start].Key, p), Act.Read, null);
                        if (top.Len > 1) Word(s, top.Start, top.Len, i, p, top.Parent, far);
                    }
                }
                if (i == g.Count) return;
                var x = g[i];
                // 文をまたいで返ることはない
                double cross = wait && i > 0 && g[i - 1].After.IndexOf('。') >= 0 ? 3 : 0;
                Read(s, i, i + 1, p, s.Stack, cross + OnceCost(x.Key, p), Act.Read, null);
                for (int len = 2; len <= 3 && i + len <= g.Count; len++) Word(s, i, len, i + len, p, s.Stack, cross);
                int last;
                bool ahead = lastRead.TryGetValue(x.Key, out last) && last >= p, silent = IsSilent(x.Key);
                Add(s, i + 1, p, s.Stack, cross + (silent ? x.Key == '也' ? .9 : .5 : 10) + (ahead ? 4 : 0), Act.Skip, i, p);
                // 後で読む
                bool kana = Stems.ContainsKey(x.Key);
                double hold = cross + .25 + (ahead ? 0 : kana ? .3 : 2);
                Add(s, i + 1, p, Put(s.Stack, i, 1, 0, false), hold, Act.Push, i, p);
                Twice twice;
                if (Reread.TryGetValue(x.Key, out twice)) First(s, i, p, Put(s.Stack, i, 1, 0, true), cross + .25);
                for (int len = 2; len <= 4 && i + len <= g.Count; len++)
                {
                    string w = string.Concat(Enumerable.Range(i, len).Select(k => char.ConvertFromUtf32(g[k].Key)).ToArray());
                    if (g[i + len - 2].After != "" || Apart(g[i + len - 2].Key) || Apart(g[i + len - 1].Key) || !joined.Contains(Pair(g[i + len - 2].Key, g[i + len - 1].Key)) && !Words.ContainsKey(w)) break;
                    Add(s, i + len, p, Put(s.Stack, i, len, 0, false), hold + .8, Act.Push, i, p);
                }
            }

            /// <summary>前後の字と熟語にならず、必ず1字で読む字。</summary>
            static bool Apart(int key) { return Reread.ContainsKey(key) || key < 0x10000 && "不弗非無莫毋勿可使令而".IndexOf((char)key) >= 0; }

            /// <summary>再読文字らしい形なのに1度しか読まないときの不利。</summary>
            double OnceCost(int key, int p)
            {
                Twice w;
                if (!Reread.TryGetValue(key, out w)) return 0;
                foreach (var a in w.After)
                {
                    if (p < t.Count && t[p].Key == key && Match(p + 1, a)) return 4;
                    foreach (var st in Stems[key]) if (Match(p, st.Kana.Substring(0, st.Hide) + a)) return 4;
                }
                return 0;
            }

            /// <summary>再読文字の1度目。</summary>
            void First(State s, int k, int p, int stack, double cost)
            {
                if (p < t.Count && t[p].Key == g[k].Key) Add(s, k + 1, p + 1, stack, cost, Act.Read, k, p);
                foreach (var st in Stems[g[k].Key]) if (Match(p, st.Kana)) Add(s, k + 1, p + st.Kana.Length, stack, cost + .5, Act.Read, k, p, st);
            }

            void Read(State s, int k, int i, int p, int stack, double cost, Act act, List<Stem> only)
            {
                if (p >= t.Count) return;
                int key = g[k].Key;
                if (t[p].Key != 0)
                {
                    if (only != null) return;
                    if (t[p].Key == key) Add(s, i, p + 1, stack, cost, act, k, p);
                    else if (!inPlain.Contains(t[p].Key) && !lastRead.ContainsKey(key)) Add(s, i, p + 1, stack, cost + 9, act, k, p, null, true);      // 別の漢字で書いてある
                    return;
                }
                int last;
                bool ahead = lastRead.TryGetValue(key, out last) && last >= p;
                List<Stem> stems = only;
                if (stems == null) Stems.TryGetValue(key, out stems);
                if (stems != null)
                    foreach (var st in stems) if (Match(p, st.Kana)) Add(s, i, p + st.Kana.Length, stack, cost + (Final.IndexOf(g[k].Text) >= 0 ? .3 : Math.Max(.3, 1 - .15 * st.Kana.Length)) + (st.Back && i == k + 1 ? 1.5 : 0) + (ahead ? .5 : 0) + (t[p].Gap != "" && i <= k ? .5 : 0), act, k, p, st);
                if (only != null || ahead) return;
                // 辞書にない読み: 次の漢字か句読点までの仮名を、まとめて読みとみなす
                int e = p + 1;
                while (e < t.Count && t[e].Key == 0 && t[e].Gap == "") e++;
                string kana = string.Concat(t.GetRange(p, e - p).Select(x => x.Kana.ToString()).ToArray());
                Add(s, i, e, stack, cost + (stems == null ? 6 : 8) + .3 * (e - p), act, k, p, new Stem { Kana = kana, Hide = kana.Length, Show = true }, true);
            }

            /// <summary>2字以上で1つの読みになる語を、仮名で書いてあるとき。</summary>
            void Word(State s, int k, int len, int i, int p, int stack, double cost)
            {
                Stem[][] ways;
                string w = string.Concat(Enumerable.Range(k, len).Select(q => char.ConvertFromUtf32(g[q].Key)).ToArray());
                if (!Words.TryGetValue(w, out ways)) return;
                foreach (var way in ways)
                {
                    string all = string.Concat(way.Select(x => x.Kana).ToArray());
                    if (all.Length > 0 && Match(p, all)) Add(s, i, p + all.Length, stack, cost + .6, Act.Read, k, p, new Way { Kana = all, Parts = way });
                }
            }
        }
        /// <summary>語の読みを、字ごとに分けたもの。</summary>
        sealed class Way : Stem { public Stem[] Parts; }

        // ---- 組み立て ----

        static void Build(List<Glyph> g, List<Token> t, string tail, List<State> path, Result result)
        {
            var order = new List<int>();                    // 読む順の字
            var second = new HashSet<int>();                // order の中で、再読文字の2度目にあたる番号
            var silent = new HashSet<int>();
            var gaps = new List<KeyValuePair<int, string>>();      // (そこまでに読んだ字の数, 句読点)
            string rest = "", extra = "";
            int doubt = 0;
            foreach (var s in path)
            {
                if (s.Act != Act.Skip && s.Act != Act.Push && t[s.From].Gap != "") gaps.Add(new KeyValuePair<int, string>(order.Count, t[s.From].Gap));
                switch (s.Act)
                {
                    case Act.Skip:
                        silent.Add(s.G);
                        if (Silent.IndexOf(g[s.G].Text) < 0) result.Notes.Add("「" + g[s.G].Text + "」の読みが書き下し文に見つかりません" + Near(g, s.G) + "。");
                        break;
                    case Act.Drop:
                        if (t[s.From].Text != "々") extra += t[s.From].Text;
                        break;
                    case Act.Okuri:
                        if (order.Count == 0) { rest += t[s.From].Text; break; }
                        var to = g[order[order.Count - 1]];
                        string gap = t[s.From].Gap;
                        // 書名などの閉じ括弧の後の仮名は、括弧の下に置く
                        if (gap != "" && gap.All(Close) && t[s.From].Kana != 'と' || to.Tail != "" && gap == "") to.Tail += t[s.From].Kana;
                        else if (second.Contains(order.Count - 1)) to.Left += t[s.From].Kana;
                        else to.Okuri += t[s.From].Kana;
                        break;
                    case Act.Read: case Act.Second:
                        var way = s.Stem as Way;
                        for (int k = 0; k < (way == null ? 1 : way.Parts.Length); k++)
                        {
                            var x = g[s.G + k];
                            var st = way == null ? s.Stem : way.Parts[k];
                            if (s.Act == Act.Second) { second.Add(order.Count); x.Left = st.Kana.Substring(st.Hide); }
                            else if (st == null) x.Yomi = s.Guess ? "" : t[s.From].Ruby;
                            else { if (st.Show) x.Yomi = st.Kana; x.Okuri = st.Kana.Substring(st.Hide); }
                            order.Add(s.G + k);
                        }
                        if (s.Guess)
                        {
                            doubt++;
                            result.Notes.Add(s.Stem == null ? "書き下し文の「" + t[s.From].Text + "」を、白文の「" + g[s.G].Text + "」にあてました" + Near(g, s.G) + "。"
                                : "「" + g[s.G].Text + "」の読みを「" + s.Stem.Kana + "」としました" + Near(g, s.G) + "。");
                        }
                        break;
                }
            }
            if (tail != "") gaps.Add(new KeyValuePair<int, string>(order.Count, tail));
            if (extra != "") result.Notes.Add("書き下し文の「" + extra + "」にあたる字が、白文に見つかりません。");
            if (rest != "") result.Notes.Add("書き下し文の先頭の「" + rest + "」は、付ける字がないので除きました。");

            Marks(g, order, path, result);
            Stops(g, order, silent, gaps);
            var b = new StringBuilder();
            foreach (var x in g) b.Append(Compose(x, result));
            result.Text = b.ToString().TrimEnd('\r');
            result.SameOrder = Check(g, order, second, silent);
            if (!result.SameOrder) result.Notes.Insert(0, "返り点どおりに読んでも、書き下し文の順になりません。返り点を確かめてください。");
        }

        static string Near(List<Glyph> g, int i)
        {
            int a = Math.Max(0, i - 2), b = Math.Min(g.Count, i + 3);
            return "（" + string.Concat(g.GetRange(a, b - a).Select(x => x.Text).ToArray()) + "）";
        }

        static readonly string[] Sets = { "㆒㆓㆔㆕", "㆖㆗㆘", "㆙㆚㆛㆜", "㆝㆞㆟" };

        /// <summary>読む順から返り点を決める。</summary>
        static void Marks(List<Glyph> g, List<int> order, List<State> path, Result result)
        {
            // 合符でつなぐ語: 先頭の字 → 字数
            var unit = new Dictionary<int, int>();
            var head = Enumerable.Range(0, g.Count).ToArray();
            var pushed = new HashSet<int>();
            for (int k = 0; k + 1 < path.Count; k++)
            {
                if (path[k].Act != Act.Push) continue;
                int len = path[k].I - path[k].G;
                if (len == 1) continue;
                unit[path[k].G] = len;
                for (int j = 0; j < len; j++) { head[path[k].G + j] = path[k].G; if (j < len - 1) g[path[k].G + j].Bar = true; }
            }
            var chains = new List<List<int>>();
            List<int> chain = null;
            var re = new HashSet<int>();
            for (int k = 1; k < order.Count; k++)
            {
                int from = order[k - 1], to = order[k];
                if (head[from] == head[to] && to == from + 1) continue;                 // 合符の中
                if (to > from) { chain = null; continue; }
                // レ点は1字の間だけ。合符の語が相手なら、隣でも二・三を使う（実物の「如カ㆔精㆓㆐通スルニ一巻ニ㆒」）
                if (!unit.ContainsKey(to) && !unit.ContainsKey(head[from]) && to + 1 == from) { re.Add(to); continue; }
                if (chain == null) { chain = new List<int> { from }; chains.Add(chain); }
                chain.Add(to);
            }
            // 中に別の返りを含むものから、一二 → 上下 → 甲乙 → 天地 の順に使う
            var level = new Dictionary<List<int>, int>();
            foreach (var c in chains.OrderBy(c => c[0] - c[c.Count - 1]))
            {
                int lo = c[c.Count - 1], hi = c[0], n = 0;
                foreach (var d in level) if (d.Key[d.Key.Count - 1] > lo && d.Key[0] < hi) n = Math.Max(n, d.Value + 1);
                while (n < Sets.Length && Sets[n].Length < c.Count) n++;
                level[c] = n;
                if (n >= Sets.Length) { result.Notes.Add("返りが深すぎて、使える返り点が足りません" + Near(g, lo) + "。"); continue; }
                for (int k = 0; k < c.Count; k++)
                    g[c[k]].Mark = Sets[n].Length == 3 && c.Count == 2 && k == 1 ? Sets[n].Substring(n == 1 ? 2 : 1, 1) : Sets[n].Substring(k, 1);
            }
            foreach (int i in re) g[i].Mark += "㆑";
        }

        /// <summary>句読点と括弧。白文にあればそれを使い、なければ書き下し文から写す。</summary>
        static void Stops(List<Glyph> g, List<int> order, HashSet<int> silent, List<KeyValuePair<int, string>> gaps)
        {
            bool kuto = g.Any(x => x.After.Any(Kuto)), bracket = g.Any(x => x.After.Any(Close) || x.Before != "");
            if (kuto && bracket) return;
            foreach (var gap in gaps)
            {
                int k = gap.Key;
                while (k > 0 && k < order.Count && order[k] < order[k - 1]) k++;      // 返っている途中なら、返り終わった所に付ける
                int m = -1;
                for (int j = 0; j < k; j++) m = Math.Max(m, order[j]);
                while (m >= 0 && m + 1 < g.Count && silent.Contains(m + 1) && Final.IndexOf(g[m + 1].Text) >= 0) m++;
                foreach (char c in gap.Value)
                {
                    if (Rules.IsOpen(c)) { if (!bracket && m + 1 < g.Count) g[m + 1].Before += c; }
                    else if (m >= 0 && (Close(c) ? !bracket : !kuto))
                    {
                        string a = g[m].After.TrimEnd('\r'), line = g[m].After.Substring(a.Length);
                        // 「…か。」と。」の後ろの句点は、閉じ括弧の前の句点と重なるので書かない
                        if (Kuto(c) && a.Length > 0 && (Kuto(a[a.Length - 1]) || Close(a[a.Length - 1]) && a.Any(Kuto))) continue;
                        g[m].After = a + c + line;
                    }
                }
            }
        }

        static string Compose(Glyph x, Result r)
        {
            string y = x.Yomi, o = x.Okuri, kana;
            if (y != "") r.Yomi++;
            if (o != "" || x.Tail != "" || x.Left != "") r.Okuri++;
            if (x.Mark != "") r.Kaeri++;
            // 1列に入らない長さなら2列に折る
            if (y.Length + o.Length > 8) kana = y != "" ? y + "／" + o : Rules.ToKata(o.Substring(0, (o.Length + 1) / 2)) + "／" + Rules.ToKata(o.Substring((o.Length + 1) / 2));
            else kana = Rules.Compose(y, o);
            if (x.Left != "") kana += "＼" + Rules.ToKata(x.Left);
            string after = x.After, close = "";
            if (x.Tail != "")
            {
                int n = 0;
                while (n < after.Length && Close(after[n])) n++;
                close = after.Substring(0, n) + Rules.ToKata(x.Tail) + Rules.Colon; after = after.Substring(n);
            }
            string mark = x.Mark + (x.Bar ? Rules.Goufu.ToString() : "");
            return x.Before + x.Text + x.Label + kana + close + x.Extra + mark + after;
        }

        /// <summary>付けた返り点だけを頼りに読み直し、書き下し文の順と同じになるかを確かめる。</summary>
        static bool Check(List<Glyph> g, List<int> order, HashSet<int> second, HashSet<int> silent)
        {
            var twice = new HashSet<int>(second.Select(k => order[k]));
            var got = Reorder(g.Select(x => x.Mark).ToArray(), g.Select(x => x.Bar).ToArray(), twice).Where(i => !silent.Contains(i));
            return got.SequenceEqual(order);
        }

        /// <summary>返り点の決まりどおりに読む順を返す。再読文字は2度出る。</summary>
        public static List<int> Reorder(string[] mark, bool[] bar, HashSet<int> twice)
        {
            var list = new List<int>();
            var done = new bool[mark.Length];
            Func<int, bool> waits = i => mark[i].IndexOf('㆑') >= 0 || Sets.Any(s => mark[i] != "" && s.IndexOf(mark[i][0]) > 0);
            for (int i = 0; i < mark.Length; i++)
            {
                if (done[i]) continue;
                if (twice.Contains(i)) list.Add(i);
                if (waits(i)) { while (bar[i]) i++; continue; }
                int at = i; char now = '\0';
                while (at >= 0)
                {
                    int first = at;
                    list.Add(at); done[at] = true;
                    while (bar[at]) { at++; list.Add(at); done[at] = true; }
                    if (mark[first] != "" && mark[first][0] != '㆑') now = mark[first][0];
                    if (first > 0 && !done[first - 1] && mark[first - 1].IndexOf('㆑') >= 0) { at = first - 1; continue; }
                    string set = Sets.FirstOrDefault(s => now != '\0' && s.IndexOf(now) >= 0);
                    at = -1;
                    if (set == null) break;
                    for (int j = first - 1; j >= 0 && at < 0; j--)
                        if (!done[j] && mark[j] != "" && set.IndexOf(mark[j][0]) > set.IndexOf(now)) at = j;
                }
            }
            return list;
        }

        // ---- 外部AIに頼むとき（文を作るだけで、送信はしない） ----

        /// <summary>AIに渡す文。頼むのは読み仮名（と、なければ書き下し文）だけで、返り点は頼まない。</summary>
        public static string Prompt(string plain, string read)
        {
            const string form = "・読み仮名は、高校生が読みにくい漢字にだけ付ける。漢字1字ごとに、直後の（ ）の中へひらがなで書く。例： 窃（ひそ）かに　東（とう）坡（ば）\n"
                + "・送り仮名は（ ）に入れない。仮名遣いは書き下し文に合わせる（歴史的仮名遣いなら歴史的仮名遣い）。\n"
                + "・答えは書き下し文だけを書く。説明、見出し、現代語訳、記号による飾りは書かない。\n";
            if (read.Trim() != "")
                return "次の漢文の書き下し文に、読み仮名を付けてください。\n\n決まり\n・書き下し文の文字、句読点、括弧、改行は、1字も変えない。足すのは（ ）の読み仮名だけ。\n" + form
                    + "\n白文\n" + plain.Trim() + "\n\n書き下し文\n" + read.Trim() + "\n";
            return "次の白文を書き下し文にして、読み仮名を付けてください。\n\n決まり\n・日本の高校の漢文の訓読に従い、歴史的仮名遣いで書く。\n"
                + "・白文にある漢字は、同じ漢字のまま書く。ただし、助詞・助動詞にあたる字（不・可・也・之・者・与・自・使など）はひらがなで書く。\n"
                + "・白文にない漢字は足さない。置き字は書かない。再読文字は「未だ…ず」のように2度読む。\n・句読点と改行は、白文にあればその位置に合わせる。\n" + form
                + "\n白文\n" + plain.Trim() + "\n";
        }

        /// <summary>AIの答えから読み仮名だけを受け取り、元の書き下し文に付ける。元の文字は変えない。元がなければ、答えをそのまま使う。</summary>
        public static string Merge(string read, string answer, out string note)
        {
            answer = Clean(answer).Trim('\r', ' ', '　', '`');
            note = "";
            if (read.Trim() == "") return answer.Replace("\r", "\r\n");
            string tail;
            string original = Clean(read);
            List<Token> a = Tokens(original, out tail), b = Tokens(answer, out tail);
            var la = a.Select(x => x.Key != 0 ? x.Key : x.Kana).ToArray(); var lb = b.Select(x => x.Key != 0 ? x.Key : x.Kana).ToArray();
            // 最長共通部分列で対応させる
            var l = new int[la.Length + 1, lb.Length + 1];
            for (int i = la.Length - 1; i >= 0; i--) for (int j = lb.Length - 1; j >= 0; j--) l[i, j] = la[i] == lb[j] ? l[i + 1, j + 1] + 1 : Math.Max(l[i + 1, j], l[i, j + 1]);
            if (l[0, 0] < la.Length * .6) { note = "答えが元の書き下し文と大きく違うので、使いませんでした。"; return read; }
            int added = 0;
            for (int i = 0, j = 0; i < la.Length && j < lb.Length;)
            {
                if (la[i] == lb[j]) { if (a[i].Ruby == "" && b[j].Ruby != "") { a[i].Ruby = b[j].Ruby; added++; } i++; j++; }
                else if (l[i + 1, j] >= l[i, j + 1]) i++; else j++;
            }
            note = added + " 字に読み仮名を付けました。" + (l[0, 0] < Math.Max(la.Length, lb.Length) ? "答えは元の書き下し文と少し違っていたので、同じ所の読み仮名だけを使いました。" : "");
            // 元の文に、漢字の番号を頼りに書き足す
            var s = new StringBuilder(); int t = 0;
            for (int i = 0; i < original.Length; i++)
            {
                int n = Rules.ParentLength(original, i);
                if (n > 0)
                {
                    int e = Rules.Scan(original, i).BodyEnd;
                    s.Append(original, i, e - i); i = e - 1;
                    bool had = e < original.Length && (original[e] == '（' || original[e] == '《');
                    while (t < a.Count && a[t].Key == 0) t++;
                    if (t < a.Count && a[t].Ruby != "" && !had && !Grouped(original, e)) s.Append("（" + a[t].Ruby + "）");
                    t++;
                    continue;
                }
                s.Append(original[i]);
            }
            return s.ToString().Replace("\r", "\r\n");
        }

        /// <summary>この字の後に続く漢字の終わりに、もう読み仮名があるか（「推敲（すいこう）」の「推」）。</summary>
        static bool Grouped(string s, int i)
        {
            while (Rules.ParentLength(s, i) > 0) i += Rules.ParentLength(s, i);
            return i < s.Length && (s[i] == '（' || s[i] == '《');
        }
    }
}
