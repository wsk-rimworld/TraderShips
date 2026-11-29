using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace TraderShips
{
    /// <summary>
    /// 「预订货物」窗口：列出该派系所有可售物品，勾数量，付定金。
    ///
    /// 目录直接从该派系各船型的 StockGenerator_ThingDefs 里收集 ——
    /// 也就是"这些船实际会带什么货"。不从全表猜，才不会出现
    /// 订了货、船来了却没有这件东西的情况。
    /// </summary>
    public class Dialog_OrderGoods : Window
    {
        /// <summary>一行 = 一种货物。</summary>
        private class Line
        {
            public ThingDef def;
            public ThingDef stuff;

            /// <summary>
            /// 预翻译好的名称。
            /// LabelCap 每次都走 Translate()，列表几百行 × 每帧重绘，是这个窗口里最容易被忽略的开销。
            /// </summary>
            public string label;

            // ── 绘制缓存 ────────────────────────────────────────────────
            //
            // 目录是 9 条船的并集，150~440 行；DoWindowContents 在 Layout、Repaint、
            // 输入事件各跑一趟，所以下面这些东西只要能做到"一次算好"，收益就是几百倍。

            /// <summary>图标：def.uiIcon，不再为每行 MakeThing 造一个商品实例。</summary>
            public Texture2D icon;
            public Color iconColor = Color.white;

            /// <summary>
            /// 截断后的名称。
            /// GenText.Truncate(string, float) 超宽后会逐字符 Substring + CalcSize 回退，
            /// 一个 30 字的名字要做十几次字体测量，不能每帧重算。
            /// </summary>
            public string shortLabel;
            public float shortLabelWidth = -1f;

            public string unitText;
            public string subtotalText;
            private int subtotalFor = -1;

            public int unitPrice;
            public int count;
            /// <summary>TextFieldNumeric 的文本缓冲；置 null 让它按 count 重新生成。</summary>
            public string buffer;

            /// <summary>这个格子是否正在被输入。挂在行对象上而不是窗口的下标上，见 DrawRow。</summary>
            public bool editing;

            public string SubtotalText()
            {
                if (subtotalFor != count || subtotalText == null)
                {
                    subtotalFor = count;
                    subtotalText = (unitPrice * count).ToString();
                }

                return subtotalText;
            }
        }

        private const float RowHeight = 34f;

        /// <summary>
        /// 不可堆叠物品（家具等）的单次预订上限。
        ///
        /// 堆叠物品订 9999 只是一个大堆，但 stackLimit == 1 的东西会真的生成
        /// 上千个独立 Thing：存档体积、交易窗格数、塞货循环全都会爆。
        /// </summary>
        private const int MaxCountForUnstackable = 5;
        private const int LeadDays = 3;
        private const int LeadTicks = LeadDays * 60000;
        private const int MinDeposit = 100;

        private readonly Pawn negotiator;
        private readonly Faction faction;
        /// <summary>主窗：扣过定金后要让它把"可用银两"缓存作废。</summary>
        private readonly Dialog_TradeDispatch parent;

        /// <summary>全目录（构造时建一次，之后不再变）。</summary>
        private readonly List<Line> lines = new List<Line>();

        /// <summary>
        /// 搜索过滤后的可见行。
        ///
        /// 滚动、裁剪、计数全部走这一份，而不是在绘制里判 keyword ——
        /// 绘制里判的话，行号就与 lines 的下标脱钩，focusedIndex 会指错行。
        /// 列表本身在窗口里不会变化，所以只在搜索词变化时重算。
        /// </summary>
        private List<Line> visible = new List<Line>();

        /// <summary>搜索词（原样，不 Trim：玩家边打空格边看结果时 Trim 会闪）。</summary>
        private string search = "";

        /// <summary>上一次算 visible 时用的搜索词，用来判断要不要重算。</summary>
        private string searchApplied = null;

        /// <summary>搜索命中计数文本；null 表示不显示。（绘制里直接用，不每帧拼）</summary>
        private string hitsLabel;

        private Vector2 scroll;

        public override Vector2 InitialSize => new Vector2(780f, 640f);

        /// <summary>
        /// 可用银两只算一次。
        /// AvailableSilver 会递归遍历全图所有容器找白银，放进每帧重绘里就是每帧一次全图扫描。
        /// </summary>
        private int silverCache = -1;

        public Dialog_OrderGoods(Pawn negotiator, Faction faction, Dialog_TradeDispatch parent)
        {
            this.negotiator = negotiator;
            this.faction = faction;
            this.parent = parent;

            closeOnAccept = false;
            closeOnCancel = true;
            absorbInputAroundWindow = true;
            forcePause = true;
            onlyOneOfTypeAllowed = true;

            BuildCatalog();

            // 先填一遍"无过滤"的结果，让第一帧就有内容可画。
            RebuildVisible();
        }

        // ── 目录 ───────────────────────────────────────────────────────────

        private void BuildCatalog()
        {
            if (negotiator == null || faction == null) return;

            Map map = negotiator.Map;
            if (map == null) return;

            HashSet<ThingDef> seen = new HashSet<ThingDef>();

            // 基因包 / 活体基因来源是"带数据的容器"，不是普通商品 ——
            // MakeLine 只认 def，造出来的是空壳。它们走独立条目，见 AppendGeneSources。
            List<ThingDef> geneSources = new List<ThingDef>();

            foreach (TraderKindDef kind in CommsShipRequest.RequestableKinds(map, faction))
            {
                if (kind == null) continue;

                // 1) 本模组自动生成的船：直接读我们自己的生成器。
                if (kind.stockGenerators != null)
                {
                    foreach (StockGenerator gen in kind.stockGenerators)
                    {
                        if (!(gen is StockGenerator_ThingDefs ours)) continue;
                        AddDef(ours.thingDef, seen, geneSources);
                    }
                }

                // 2) 原版 / 其它模组手写的船：它们用的是 StockGenerator_SingleDef，
                //    货单在 VanillaTraderKinds 里单独建过表（反射读私有字段）。
                //    不收这一步的话，装了本模组之后原版商船卖的东西全都订不到。
                foreach (ThingDef def in VanillaTraderKinds.DeffFor(kind))
                {
                    AddDef(def, seen, geneSources);
                }
            }

            AppendGeneSources(geneSources);

            lines.Sort((a, b) => string.Compare(a.label, b.label, System.StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// 收录一件货。
        ///
        /// 两种情况单独处理，不能进普通目录：
        ///   - 白银是结算手段；
        ///   - Genepack / Xenogerm 是"带数据的容器"，def 本身没有货，要造出实例才有基因。
        ///     它们攒到 geneSources 里，交给 AppendGeneSources 走另一条路。
        /// </summary>
        private void AddDef(ThingDef def, HashSet<ThingDef> seen, List<ThingDef> geneSources)
        {
            if (def == null) return;
            if (def == ThingDefOf.Silver) return;

            if (GeneShipping.IsGeneCarrier(def))
            {
                if (!geneSources.Contains(def)) geneSources.Add(def);
                return;
            }

            if (!seen.Add(def)) return;

            // 单件货构造失败不能让整个窗口打不开 —— 那会让父窗每帧刷异常。
            // StockGenerator_ThingDefs 里同样的调用也是这么包的。
            try
            {
                lines.Add(MakeLine(def));
            }
            catch (System.Exception e)
            {
                Log.WarningOnce("[TraderShips] order catalog skipped " + def.defName
                    + ": " + e.Message, def.shortHash ^ 0x0D3E7);
            }
        }

        private static Line MakeLine(ThingDef def)
        {
            ThingDef stuff = GameComponent_ShipOrders.StuffFor(def);

            Line line = new Line();
            line.def = def;
            line.stuff = stuff;
            line.label = def.LabelCap.ToString();
            line.icon = SafeIcon(def);
            line.iconColor = def.uiIconColor;

            // 单价取单件市值：和贸易窗里的基准价同源，玩家不会觉得"预订比现货贵"。
            // 市值为 0 的东西（原版里确实有）按 1 银算，否则定金永远是 0，订单白送。
            //
            // 以前这里为每件货 MakeThing 一次来读 MarketValue —— 开窗就造 150~440 个
            // 纯展示用的商品实例，还全都要活到窗口关闭。GetStatValueAbstract 直接读 def，
            // 不开实例。
            float value = def.GetStatValueAbstract(StatDefOf.MarketValue, stuff);
            if (value <= 0f) value = def.BaseMarketValue;

            line.unitPrice = Mathf.Max(1, Mathf.RoundToInt(value));
            line.unitText = line.unitPrice.ToString();
            line.count = 0;

            return line;
        }

        // ── 基因来源（基因商的货） ──────────────────────────────────────────

        /// <summary>
        /// 基因商卖的不是「基因包」这个 def，而是「装着某些基因的基因包实例」——
        /// 空基因包在游戏里毫无用途（放进基因库也提取不出任何基因）。
        ///
        /// 所以目录里给基因来源单独开条目：
        ///   Genepack   → 随机基因包（基因由 GeneShipping.GenesFor 现生成）
        ///   Xenogerm   → 预制异种胚（同上）
        /// 每种来源一条，数量由玩家决定，而不是生成出几十条"基因包 1 号/2 号"。
        /// </summary>
        private void AppendGeneSources(List<ThingDef> sources)
        {
            if (sources == null || sources.Count == 0) return;

            for (int i = 0; i < sources.Count; i++)
            {
                ThingDef def = sources[i];
                if (def == null) continue;

                try
                {
                    Line line = MakeGeneLine(def);
                    if (line != null) lines.Add(line);
                }
                catch (System.Exception e)
                {
                    Log.WarningOnce("[TraderShips] gene source skipped " + def.defName + ": " + e.Message,
                        def.shortHash ^ 0x7E21);
                }
            }
        }

        /// <summary>
        /// 取图标，只接受 Texture2D。
        ///
        /// def.uiIcon 返回的是 Texture，个别模组的贴图走 RenderTexture 路径。
        /// Widgets.DrawTextureFitted 对非 Texture2D 会每趟 new 一个包装对象且不释放，
        /// 400 行 × 每帧 2~3 趟就是持续的显存泄漏 —— 宁可画成灰框。
        /// </summary>
        private static Texture2D SafeIcon(ThingDef def)
        {
            try
            {
                Texture icon = def.uiIcon;
                return icon as Texture2D;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 基因来源行的单价。
        ///
        /// 不能直接用 def 的市值：Genepack 的 MarketValue 是 100，而一个装了两三个
        /// 好基因的基因包在游戏里能卖到上千 —— 用 def 价等于让玩家用白菜价订到神基因。
        /// 折中做法：按"每包平均基因数 × 单基因市场价"估，再加上 def 自己的市值。
        /// </summary>
        private static Line MakeGeneLine(ThingDef def)
        {
            Line line = new Line();
            line.def = def;
            line.stuff = null;
            line.label = GeneShipping.OrderLabelFor(def);
            line.icon = SafeIcon(def);
            line.iconColor = def.uiIconColor;

            float baseValue = def.GetStatValueAbstract(StatDefOf.MarketValue, null);
            if (baseValue <= 0f) baseValue = def.BaseMarketValue;

            float perPackage = GeneShipping.EstimatedValuePerPackage(def);
            float value = baseValue + perPackage;

            line.unitPrice = Mathf.Max(1, Mathf.RoundToInt(value));
            line.unitText = line.unitPrice.ToString();
            line.count = 0;

            return line;
        }

        // ── 搜索 ───────────────────────────────────────────────────────────

        /// <summary>
        /// 按搜索词重算可见行。
        /// 只在搜索词变化时调用，不在绘制里调用 —— 行数是全目录规模（原版商船
        /// 全加进来之后 400+ 行），每帧重算一次 ToLower + IndexOf 就是几百次字符串比较。
        ///
        /// 匹配规则与主窗的派系搜索保持一致：不区分大小写、中文直接包含匹配，
        /// 同时匹配名称和内部 defName（玩家有时候就是想要 defName，模组中文名
        /// 翻译得很怪的物品只能靠它找）。
        /// </summary>
        private void RebuildVisible()
        {
            if (searchApplied == search && visible != null) return;
            searchApplied = search;

            string needle = search == null ? "" : search.Trim();

            if (needle.Length == 0)
            {
                visible.Clear();
                visible.AddRange(lines);
                scroll.y = 0f;
                hitsLabel = null;
                return;
            }

            // 逐行判定。行数在几百这个量级，重建又只在按键时发生，
            // 没必要再预拼一个拼接串 —— 那样反而多一份常驻内存，
            // 而且 label 里带换行时还得担心切分错位。
            visible.Clear();
            for (int i = 0; i < lines.Count; i++)
            {
                Line line = lines[i];
                if (Matches(line, needle)) visible.Add(line);
            }

            // 计数文本在这里算一次，绘制路径里直接读字段。
            hitsLabel = visible.Count == lines.Count
                ? null
                : "TraderShipsOrderSearchHits".Translate(
                    visible.Count.ToString().Named("SHOWN"),
                    lines.Count.ToString().Named("TOTAL")).ToString();

            scroll.y = 0f;
        }

        /// <summary>
        /// 单行是否命中。
        ///
        /// OrdinalIgnoreCase 而不是 ToLowerInvariant 再比：
        /// 后者每行每次都要分配一个新字符串，搜索是逐键触发的，几百行 × 几千次按键就是几十万次分配。
        /// OrdinalIgnoreCase 的大小写折叠对中文无影响（中文没有大小写），
        /// 对英文物品名足够。
        /// </summary>
        private static bool Matches(Line line, string needle)
        {
            if (line == null || line.def == null) return false;

            if (line.label != null
                && line.label.IndexOf(needle, System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            string defName = line.def.defName;
            return defName != null
                && defName.IndexOf(needle, System.StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // ── 计算 ───────────────────────────────────────────────────────────

        /// <summary>
        /// 全部选中货物的总价。
        ///
        /// 用 long 累加：40 行高价货各订 9999 件时 int 会溢出成负数，
        /// 定金跟着变成 100（最低价），等于白送。
        /// </summary>
        private long TotalCost()
        {
            long total = 0;

            foreach (Line line in lines)
            {
                if (line.count <= 0) continue;
                total += (long)line.unitPrice * line.count;
            }

            return total;
        }

        /// <summary>定金 = 总价 × 10%，不足 100 银按 100 银收。</summary>
        /// <summary>定金 = 总价 × 10%，不足 100 银按 100 银收。超过 int 上限时按上限收，不溢出。</summary>
        private static int DepositFor(long total)
        {
            if (total <= 0) return 0;

            double deposit = total * 0.1;
            if (deposit > int.MaxValue) return int.MaxValue;

            return Mathf.Max(MinDeposit, Mathf.RoundToInt((float)deposit));
        }

        private int CachedSilver()
        {
            if (silverCache < 0)
            {
                silverCache = CommsShipRequest.AvailableSilver(negotiator == null ? null : negotiator.Map);
            }

            return silverCache;
        }

        public override void PreClose()
        {
            base.PreClose();

            if (parent != null) parent.InvalidateSilverCache();
        }

        // ── 绘制 ───────────────────────────────────────────────────────────

        public override void DoWindowContents(Rect inRect)
        {
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(0f, 0f, inRect.width, 30f),
                "TraderShipsOrderTitle".Translate((faction != null ? faction.Name : "").Named("FACTION")));
            Text.Font = GameFont.Small;

            if (lines.Count == 0)
            {
                Widgets.Label(new Rect(0f, 40f, inRect.width, 24f), "TraderShipsOrderEmpty".Translate());
                DrawBottomBar(new Rect(0f, inRect.height - 104f, inRect.width, 104f));
                return;
            }
            const float headerHeight = 26f;
            const float searchHeight = 30f;
            float bottomHeight = 104f;

            DrawSearchBar(new Rect(0f, 32f, inRect.width, searchHeight));

            float headerTop = 32f + searchHeight + 2f;
            DrawHeader(new Rect(0f, headerTop, inRect.width, headerHeight));

            Rect listRect = new Rect(0f, headerTop + headerHeight + 2f, inRect.width,
                inRect.height - headerTop - headerHeight - 6f - bottomHeight);
            DrawList(listRect);

            DrawBottomBar(new Rect(0f, inRect.height - bottomHeight, inRect.width, bottomHeight));
        }

        /// <summary>
        /// 搜索框。
        ///
        /// 原版商船接进来之后目录会到 400 行往上，没有搜索就只能靠滚轮从头翻到尾。
        /// 输入框一变化就重算可见行并回到列表顶部 —— 不重置滚动位置的话，
        /// 过滤后行数变少，scroll.y 还停在旧值上，画面会是一片空白。
        /// </summary>
        private void DrawSearchBar(Rect rect)
        {
            float clearWidth = 26f;
            Rect fieldRect = new Rect(rect.x, rect.y, rect.width - clearWidth - 6f, rect.height);

            string before = search ?? "";
            string typed = Widgets.TextField(fieldRect, before);
            if (typed != before)
            {
                search = typed;
                ClearEditing();
                RebuildVisible();
            }

            // 空框时给一句提示。Widgets.TextField 没有原生 placeholder，
            // 只能自己叠一层灰字 —— 但这层必须在 TextField 之后画，否则会被输入框盖掉。
            if (search.NullOrEmpty())
            {
                GUI.color = new Color(1f, 1f, 1f, 0.35f);
                Widgets.Label(fieldRect.ContractedBy(4f), "TraderShipsOrderSearchPlaceholder".Translate());
                GUI.color = Color.white;
            }

            // 一键清空。搜索框里的文字不好用键盘全删时（中文输入法尤其别扭），
            // 这个小按钮是最快回到全目录的路径。
            Rect clearRect = new Rect(fieldRect.xMax + 6f, rect.y, clearWidth, rect.height);
            bool hasSearch = !search.NullOrEmpty();

            if (hasSearch)
            {
                if (Widgets.ButtonText(clearRect, "×"))
                {
                    search = "";
                    ClearEditing();
                    RebuildVisible();
                }
            }
            else
            {
                Widgets.ButtonText(clearRect, "×", false, false, Color.gray);
            }

            // 结果计数贴在搜索框右侧、标题栏下方 —— 玩家打完字最想知道的就是"剩几条"。
            //
            // 文本在 RebuildVisible 里就算好：这里每帧跑 2~3 趟，
            // Translate + 两次 ToString().Named() 每趟都要新建 TaggedString 和两个对象。
            if (hitsLabel != null)
            {
                Text.Anchor = TextAnchor.MiddleRight;
                GUI.color = visible.Count == 0 ? new Color(1f, 0.6f, 0.6f) : Color.gray;
                Widgets.Label(new Rect(fieldRect.x, fieldRect.y, fieldRect.width - 6f, fieldRect.height), hitsLabel);
                GUI.color = Color.white;
                Text.Anchor = TextAnchor.UpperLeft;
            }
        }

        private void DrawHeader(Rect rect)
        {
            Widgets.DrawBoxSolid(rect, new Color(0.16f, 0.16f, 0.16f, 0.7f));

            Widgets.Label(new Rect(rect.x + 38f, rect.y + 4f, rect.width - 400f, 20f),
                "TraderShipsOrderColumnGoods".Translate());

            GUI.color = Color.gray;
            Widgets.Label(new Rect(rect.xMax - 340f, rect.y + 4f, 80f, 20f),
                "TraderShipsOrderColumnPrice".Translate());
            Widgets.Label(new Rect(rect.xMax - 250f, rect.y + 4f, 120f, 20f),
                "TraderShipsOrderColumnCount".Translate());
            Widgets.Label(new Rect(rect.xMax - 108f, rect.y + 4f, 100f, 20f),
                "TraderShipsOrderColumnSubtotal".Translate());
            GUI.color = Color.white;
        }

        private void DrawList(Rect rect)
        {
            Widgets.DrawBoxSolid(rect, new Color(0.13f, 0.13f, 0.13f, 0.6f));

            // 列表永远画 visible，不画 lines：搜索时行序必须与 index 一致，
            // 否则 focusedIndex 会指到另一行上去。
            if (visible.Count == 0)
            {
                GUI.color = Color.gray;
                Widgets.Label(rect.ContractedBy(12f).TopPart(24f), "TraderShipsOrderNoMatch".Translate());
                GUI.color = Color.white;
                return;
            }

            Rect view = new Rect(0f, 0f, rect.width - 18f, visible.Count * RowHeight);
            Widgets.BeginScrollView(rect.ContractedBy(2f), ref scroll, view);

            // 只画可见行。
            //
            // 目录 150~440 行，可视区只有 12 行左右；不裁剪的话每趟要把所有行的
            // 图标、两个按钮、输入框、文本全画一遍，而 DoWindowContents 每帧要跑 2~3 趟
            // （Layout / Repaint / 输入），95% 以上是屏幕外的白活。
            int first = Mathf.Max(0, Mathf.FloorToInt(scroll.y / RowHeight) - 1);
            int last = Mathf.Min(visible.Count - 1,
                Mathf.CeilToInt((scroll.y + rect.height) / RowHeight) + 1);

            for (int i = first; i <= last; i++)
            {
                DrawRow(new Rect(0f, i * RowHeight, view.width, RowHeight), visible[i]);
            }

            Widgets.EndScrollView();
        }

        /// <summary>把所有行的编辑态关掉。同一时刻只允许一个格子被编辑。</summary>
        private void ClearEditing()
        {
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i] != null) lines[i].editing = false;
            }
        }

        /// <summary>该行允许的最大数量：可堆叠看堆叠上限，不可堆叠只给个位数。</summary>
        private static int MaxCountFor(Line line)
        {
            if (line == null || line.def == null) return 0;

            // 基因包每个都是独立实例、每次都要现场抽基因，上限压到 20 ——
            // 和 GameComponent_ShipOrders.MaxGenePerOrder 必须一致，
            // 不然玩家在界面上订 9999 个，到货时只塞进去 20 个。
            if (GeneShipping.IsGeneCarrier(line.def))
            {
                return GameComponent_ShipOrders.MaxGenePerOrder;
            }

            if (line.def.stackLimit > 1) return 9999;
            return Mathf.Min(MaxCountForUnstackable, Mathf.Max(1, line.def.stackLimit));
        }

        private void DrawRow(Rect rect, Line line)
        {
            if (Mouse.IsOver(rect)) Widgets.DrawHighlight(rect);

            // 从右往左排：小计 | + | 数量 | − | 单价 | 名称图标
            Rect subtotalRect = new Rect(rect.xMax - 6f - 96f, rect.y + 6f, 96f, 22f);
            Rect plusRect = new Rect(subtotalRect.x - 8f - 24f, rect.y + 5f, 24f, 24f);
            Rect fieldRect = new Rect(plusRect.x - 4f - 64f, rect.y + 5f, 64f, 24f);
            Rect minusRect = new Rect(fieldRect.x - 4f - 24f, rect.y + 5f, 24f, 24f);
            Rect unitRect = new Rect(minusRect.x - 8f - 80f, rect.y + 6f, 80f, 22f);

            Rect iconRect = new Rect(rect.x + 6f, rect.y + 4f, 26f, 26f);
            if (line.icon != null)
            {
                GUI.color = line.iconColor;
                Widgets.DrawTextureFitted(iconRect, line.icon, 1f);
                GUI.color = Color.white;
            }
            else
            {
                Widgets.DrawBoxSolid(iconRect, new Color(0.3f, 0.3f, 0.3f));
            }

            float textWidth = Mathf.Max(60f, unitRect.x - 8f - (iconRect.xMax + 8f));
            Rect labelRect = new Rect(iconRect.xMax + 8f, rect.y + 7f, textWidth, 22f);

            // 同一行的截断结果复用，列宽变了才重算（窗口不可缩放，实际上只算一次）。
            if (line.shortLabel == null || !Mathf.Approximately(line.shortLabelWidth, textWidth))
            {
                line.shortLabel = line.label.Truncate(textWidth);
                line.shortLabelWidth = textWidth;
            }

            Widgets.Label(labelRect, line.shortLabel);

            if (Mouse.IsOver(labelRect))
            {
                TooltipHandler.TipRegion(labelRect, new TipSignal(line.label, line.def.shortHash));
            }

            GUI.color = Color.gray;
            Text.Anchor = TextAnchor.MiddleRight;
            Widgets.Label(unitRect, line.unitText);
            Text.Anchor = TextAnchor.UpperLeft;
            GUI.color = Color.white;

            if (Widgets.ButtonText(minusRect, "-"))
            {
                line.count = Mathf.Max(0, line.count - 1);
                line.buffer = null;
            }

            // 只有正在编辑的那一行才画 TextFieldNumeric。
            //
            // 它内部会 GUI.SetNextControlName("TextFieldNumeric"+y+"_"+x) + GUI.TextField
            // + int.TryParse，每行每趟三次字符串分配。400 行 × 每帧 2~3 趟就是上千次，
            // 而玩家同一时刻只会编辑一个格子。
            //
            // 选中状态挂在 Line 对象上（line.editing），不是挂在下标上：
            // 搜索过滤会让同一个下标指向另一件货，用下标的话玩家打字打到一半改个搜索词，
            // 正在编辑的数字就跳到别的货物上去了。
            if (line.editing)
            {
                Widgets.TextFieldNumeric(fieldRect, ref line.count, ref line.buffer, 0f, MaxCountFor(line));

                if (Event.current.type == EventType.MouseDown
                    && !fieldRect.Contains(Event.current.mousePosition)
                    && !Mouse.IsOver(fieldRect))
                {
                    line.editing = false;
                }
            }
            else if (Widgets.ButtonText(fieldRect, line.count.ToString()))
            {
                // 同一时刻只允许一个格子处于编辑态。
                ClearEditing();
                line.editing = true;
            }

            if (Widgets.ButtonText(plusRect, "+"))
            {
                line.count = Mathf.Min(MaxCountFor(line), line.count + 1);
                line.buffer = null;
            }

            GUI.color = line.count > 0 ? Color.white : Color.gray;
            Text.Anchor = TextAnchor.MiddleRight;
            Widgets.Label(subtotalRect, line.SubtotalText());
            Text.Anchor = TextAnchor.UpperLeft;
            GUI.color = Color.white;
        }

        private void DrawBottomBar(Rect rect)
        {
            Widgets.DrawLineHorizontal(rect.x, rect.y - 4f, rect.width);

            long total = TotalCost();
            int deposit = DepositFor(total);
            int silver = CachedSilver();

            Widgets.Label(new Rect(rect.x + 4f, rect.y + 6f, rect.width - 200f, 22f),
                "TraderShipsOrderTotal".Translate(total.ToString().Named("TOTAL")));

            Widgets.Label(new Rect(rect.x + 4f, rect.y + 28f, rect.width - 200f, 22f),
                "TraderShipsOrderDeposit".Translate(deposit.ToString().Named("DEPOSIT")));

            bool affordable = silver >= deposit && total > 0;
            GUI.color = silver < deposit ? new Color(1f, 0.55f, 0.55f) : Color.white;
            Widgets.Label(new Rect(rect.x + 4f, rect.y + 50f, rect.width - 200f, 22f),
                "TraderShipsOrderSilver".Translate(silver.ToString().Named("SILVER")));
            GUI.color = Color.white;

            string reason = null;
            if (total <= 0) reason = "TraderShipsOrderNothingSelected".Translate();
            else if (silver < deposit)
                reason = "TraderShipsOrderNotEnoughDeposit".Translate(deposit.ToString().Named("DEPOSIT"));

            if (reason != null)
            {
                GUI.color = Color.gray;
                Widgets.Label(new Rect(rect.x + 4f, rect.y + 72f, rect.width - 260f, 22f), reason);
                GUI.color = Color.white;
            }

            Rect confirmRect = new Rect(rect.xMax - 156f, rect.y + 30f, 150f, 34f);
            Rect cancelRect = new Rect(confirmRect.x - 8f - 100f, rect.y + 30f, 100f, 34f);

            if (!affordable)
            {
                Widgets.ButtonText(confirmRect, "TraderShipsOrderConfirm".Translate(), false, false, Color.gray);
            }
            else if (Widgets.ButtonText(confirmRect, "TraderShipsOrderConfirm".Translate()))
            {
                Confirm(total, deposit);
            }

            if (Widgets.ButtonText(cancelRect, "Cancel".Translate()))
            {
                Close();
            }
        }

        // ── 成交 ───────────────────────────────────────────────────────────

        /// <summary>
        /// 扣定金、建订单。
        ///
        /// 定金是订单唯一的凭据，所以必须先扣、且必须扣足：扣到一半就放行，
        /// 等于白送一船货（玩家在窗口开着的时候把银搬走就能触发）。
        /// 扣不足就整笔撤回，不留半成品订单。
        /// </summary>
        private void Confirm(long total, int deposit)
        {
            Map map = negotiator == null ? null : negotiator.Map;
            if (map == null) return;

            // 没有订单组件就没有地方放这笔订单 —— 先确认能存再收钱。
            if (GameComponent_ShipOrders.Instance == null) return;

            int paid = CommsShipRequest.PaySilverFrom(map, deposit);
            if (paid < deposit)
            {
                CommsShipRequest.RefundSilverTo(map, paid);

                Messages.Message("TraderShipsOrderDepositShort".Translate(
                    paid.ToString().Named("PAID"),
                    deposit.ToString().Named("COST")),
                    MessageTypeDefOf.NegativeEvent, false);

                silverCache = -1;
                return;
            }

            // 从"钱已扣"到"订单已入库"之间任何一步抛异常，都必须把钱退回来。
            // 对照 ShipPurchase.BuyShip 的既有做法：扣了钱没办成事就是玩家的净损失。
            try
            {

            int dueTick = Find.TickManager.TicksGame + LeadTicks;

            // 必须扫 lines 而不是 visible：玩家可以在搜索状态下勾完货，
            // 再改搜索词把那一行过滤掉 —— 只扫 visible 的话，
            // 那笔钱已经从 total 算进定金了，货却是不会下单的：
            // 玩家付了钱，一个订单也没有。
            List<Line> paying = new List<Line>();
            long actual = 0;
            foreach (Line line in lines)
            {
                if (line.count <= 0) continue;

                paying.Add(line);
                actual += (long)line.unitPrice * line.count;
            }

            // 定金已经扣了，但一行都没选中（理论上被 DrawBottomBar 的 total <= 0 挡住，
            // 这里是第二道闸）：直接退款收尾，不要建出一批 count 为 0 的空订单。
            //
            // 只判 paying.Count：`total` 是 DrawBottomBar 传进来的旧值，
            // 玩家在窗口里改数量的那一帧两者可能不同步。用 paying 现算的 actual 才准。
            if (paying.Count == 0 || actual <= 0)
            {
                CommsShipRequest.RefundSilverTo(map, paid);
                silverCache = -1;
                return;
            }

            List<ShipOrder> placed = new List<ShipOrder>(paying.Count);

            // 定金按金额比例摊到每一行，最后一行吃零头 ——
            // 保证 ΣdepositPaid 正好等于实扣的定金，将来逐单退款时不会凭空多出或少掉几银。
            int allocated = 0;
            long weightSoFar = 0;

            for (int i = 0; i < paying.Count; i++)
            {
                Line line = paying[i];
                weightSoFar += (long)line.unitPrice * line.count;

                int share = i == paying.Count - 1
                    ? deposit - allocated
                    : (int)((long)deposit * weightSoFar / actual) - allocated;

                allocated += share;

                ShipOrder order = new ShipOrder();
                order.factionDefName = faction.def.defName;
                order.thingDefName = line.def.defName;
                order.count = line.count;
                order.dueTick = dueTick;
                order.depositPaid = share;

                placed.Add(order);
            }

            GameComponent_ShipOrders.PlaceOrders(placed);

            Messages.Message("TraderShipsOrderPlaced".Translate(
                LeadDays.ToString().Named("DAYS")), MessageTypeDefOf.PositiveEvent, false);

            silverCache = -1;
            Close();
            }
            catch (System.Exception e)
            {
                // 钱已经扣了但订单没建成 —— 全额退回，窗口留着让玩家重试。
                Log.Warning("[TraderShips] order placement failed, refunding " + paid + ": " + e);
                CommsShipRequest.RefundSilverTo(map, paid);

                Messages.Message("TraderShipsOrderFailedRefund".Translate(
                    paid.ToString().Named("DEPOSIT")), MessageTypeDefOf.NegativeEvent, false);

                silverCache = -1;
            }
        }
    }
}