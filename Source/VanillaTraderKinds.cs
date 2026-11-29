using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace TraderShips
{
    /// <summary>
    /// 原版商船类型的「可预订货物」扩展层。
    ///
    /// 背景：
    ///   「预订货物」窗口的目录只收集 StockGenerator_ThingDefs —— 也就是本模组
    ///   自动生成的船才有的生成器。原版的 Orbital_* 商船（含 Odyssey 的
    ///   交易所船型）用的是 StockGenerator_SingleDef，它们的货一件都进不了目录，
    ///   于是玩家装了本模组之后就订不到原版商船卖的东西。
    ///
    /// 做法：
    ///   不改原版 def，也不往 kind.stockGenerators 里塞东西（那会改动共享的
    ///   def 实例，交易窗、估价、存档都会跟着变），而是单独维护一张
    ///   「船型 → 可预订的 ThingDef 列表」的旁表。目录、交付时的选船都读这张表，
    ///   原版商船的实际货单保持原样。
    ///
    /// 记账方式：
    ///   表在启动期和每次开窗时都会补建（Ensure），按 defName 做 key，
    ///   不缓存 Def 引用，所以中途加删模组不会留下悬空条目。
    /// </summary>
    [StaticConstructorOnStartup]
    public static class VanillaTraderKinds
    {
        /// <summary>
        /// 船型 defName → 该船可以预订的 ThingDef。
        ///
        /// 值是「建表时证明过自己拿得到」的 def 实例，ThingDef 在加载完成后不会变，
        /// 所以这里持引用是安全的（ThingDef 不是热重载对象）。
        /// </summary>
        private static readonly Dictionary<string, List<ThingDef>> cache
            = new Dictionary<string, List<ThingDef>>();

        /// <summary>建过表的船型，避免每帧重扫；纯字符串，删模组也不会挂住对象。</summary>
        private static readonly HashSet<string> built = new HashSet<string>();

        /// <summary>
        /// 建表时机：**不**在静态构造器里做。
        ///
        /// 静态构造器什么时候跑取决于首次被谁引用；而 FactionShipGenerator 同样挂了
        /// StaticConstructorOnStartup，并会在这时候往 DefDatabase 里新注册
        /// TraderShipsAuto_* 船型。这里先把全表扫一遍，那些新船型就全部漏掉。
        /// 改成懒建：谁问谁触发（DeffFor），外加 Generate 结束后的 EnsureAll。
        /// </summary>

        /// <summary>把所有已加载的轨道商船型过一遍，缺表的补上。</summary>
        public static void EnsureAll()
        {
            try
            {
                foreach (TraderKindDef kind in DefDatabase<TraderKindDef>.AllDefsListForReading)
                {
                    if (kind == null) continue;
                    Ensure(kind);
                }
            }
            catch (Exception e)
            {
                Log.Error("[TraderShips] Extended vanilla trader kinds failed: " + e);
            }
        }

        /// <summary>只对该船型建表。返回的可预订列表可能为空，但不会返回 null。</summary>
        public static IList<ThingDef> DeffFor(TraderKindDef kind)
        {
            if (kind == null) return EmptyList;

            Ensure(kind);

            string key = KeyOf(kind);
            List<ThingDef> list;
            if (key != null && cache.TryGetValue(key, out list)) return list;

            return EmptyList;
        }

        private static readonly List<ThingDef> EmptyList = new List<ThingDef>();

        /// <summary>
        /// 该船型卖不卖这件货 —— 目录去重、交付时挑船都用这一条。
        /// 本模组自己的船走 HandlesThingDef；原版船走这里，外加它自己的生成器。
        /// </summary>
        public static bool Handles(TraderKindDef kind, ThingDef thing)
        {
            if (kind == null || thing == null) return false;

            IList<ThingDef> extended = DeffFor(kind);
            for (int i = 0; i < extended.Count; i++)
            {
                if (extended[i] == thing) return true;
            }

            return false;
        }

        private static string KeyOf(TraderKindDef kind)
        {
            return kind.defName.NullOrEmpty() ? null : kind.defName;
        }

        /// <summary>
        /// 建表。幂等，被重复调用只会覆盖同一条 key。
        ///
        /// 只收「真能生成、真能交易」的 def：
        ///   - 生成器必须是 StockGenerator_SingleDef / StockGenerator_ThingDefs
        ///     这类"指名道姓"的，分类/tag 那种动态货单没法预约（玩家订的是一条具体商品）。
        ///   - 用 TradeUtility 的 UnwantedByTrade 之类做不了静态判断，改成
        ///     "能不能 MakeThing 出来"这个更硬的判据，能造出来才可能塞进船里。
        /// </summary>
        private static void Ensure(TraderKindDef kind)
        {
            string key = KeyOf(kind);
            if (key == null) return;
            if (built.Contains(key)) return;

            built.Add(key);

            List<ThingDef> defs = new List<ThingDef>();
            HashSet<ThingDef> seen = new HashSet<ThingDef>();

            if (kind.stockGenerators != null)
            {
                foreach (StockGenerator gen in kind.stockGenerators)
                {
                    ThingDef thing = StockedDef(gen);
                    if (thing == null) continue;

                    // 白银是结算手段，不是商品；订单目录里本来也排除它。
                    if (thing == ThingDefOf.Silver) continue;

                    if (!CanShip(thing)) continue;
                    if (!seen.Add(thing)) continue;

                    defs.Add(thing);
                }
            }

            if (defs.Count > 0)
            {
                defs.Sort((a, b) => string.Compare(a.label, b.label, StringComparison.OrdinalIgnoreCase));
            }

            cache[key] = defs;
        }

        /// <summary>
        /// 从生成器里取出它实际挂着的 ThingDef。
        ///
        /// 复用 Dialog_TradeDispatch.StockedDefOf —— 它已经把
        /// StockGenerator_SingleDef 的私有字段反射出来了，
        /// 两处各自反射会得到两份 FieldInfo 和两种失效时机。
        /// </summary>
        private static ThingDef StockedDef(StockGenerator gen)
        {
            if (gen == null) return null;

            try
            {
                return Dialog_TradeDispatch.StockedDefOf(gen);
            }
            catch (Exception e)
            {
                Log.WarningOnce("[TraderShips] Could not read a stock generator's ThingDef: " + e.Message, 0x5D1A);
                return null;
            }
        }

        /// <summary>
        /// 这件东西能不能进"可预订"目录。
        ///
        /// 只有静态判据，**不做 MakeThing 试探**：
        ///   1) Category 必须是 Item —— 建筑、地形、动物生成不出可搬运的商品；
        ///   2) 必须有贴图 —— 订单窗口每行要画图标，缺图那行是空白，玩家只会以为是 bug；
        ///   3) 堆叠上限必须 &gt; 0 —— 上限 0 的物品塞不进货舱。
        ///
        /// 以前这里会 MakeThing 一次再 Destroy 来"验可造性"，但全表建表时要跑
        /// 上千次（300~2000 次 ThingMaker + 销毁入队），换来的是一个开窗时
        /// AddDef 里同样的 try/catch 就能兜住的事 —— 纯粹的启动期白活。
        /// </summary>
        private static bool CanShip(ThingDef thing)
        {
            if (thing == null) return false;
            if (thing.category != ThingCategory.Item) return false;
            if (thing.stackLimit <= 0) return false;
            if (thing.graphicData == null || thing.graphicData.texPath.NullOrEmpty()) return false;

            return true;
        }
    }
}
