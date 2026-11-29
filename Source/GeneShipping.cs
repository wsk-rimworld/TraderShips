using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace TraderShips
{
    /// <summary>
    /// 基因商（Gene Trader）的货：带基因的基因包 / 预制异种胚。
    ///
    /// 为什么单独一个类：
    ///   普通商品是"一种 def = 一条商品"，而基因包的 def 只有一个（Genepack），
    ///   货在实例里（GeneSet）。订单目录、塞货、估价三处都要懂这层区别，
    ///   散在三个文件里各写一遍必然走形，所以集中到这里。
    ///
    /// 关键 API（已用 tools/ildll.py 反编译 Assembly-CSharp.dll 核实，不是凭印象）：
    ///   GeneUtility.GenerateGeneSet()            public static GeneSet，无参
    ///   Genepack.Initialize(GeneSet)             public，把基因塞进实例
    ///   Genepack.PostMake()                      会自己 GenerateGeneSet()，
    ///                                            所以 MakeThing 出来立刻就有基因，
    ///                                            我们不重复生成，只在需要时覆盖
    /// </summary>
    public static class GeneShipping
    {
        /// <summary>基因包 / 异种胚——"带数据的容器"。</summary>
        public static bool IsGeneCarrier(ThingDef def)
        {
            if (def == null) return false;

            // 不用 defName.StartsWith("Gene")：其它模组的 "GeneSeed" 之类会被误判。
            // 直接按 thingClass 判，BioTech 的两种容器分别是 Genepack 和 Xenogerm。
            Type cls = def.thingClass;
            if (cls == null) return false;

            return typeof(Genepack).IsAssignableFrom(cls)
                || typeof(Xenogerm).IsAssignableFrom(cls);
        }

        /// <summary>目录里这一行显示什么名字。</summary>
        public static string OrderLabelFor(ThingDef def)
        {
            if (def == null) return "";
            return def.LabelCap.ToString();
        }

        /// <summary>
        /// 一个随机基因包大概值多少。
        ///
        /// Genepack 的 def 市值固定 100，可实际价值全在基因里：
        /// 一包"温血 + 夜视"和"死亡兴奋 + 群体控制"完全不是一个价。
        /// 这里按"原版 GenerateGeneSet 的期望基因数 × 单个基因的平均市值"估，
        /// 再保守打折 —— 估高会让玩家觉得被宰，估低就是白送，宁高勿低。
        ///
        /// 每包按 3 个基因算：GeneCountProbabilities 的重心就在 2~4 之间。
        /// </summary>
        private const float ExpectedGenesPerPack = 3f;

        /// <summary>基因市值的整体折算系数（随机包多半抽到平庸基因）。</summary>
        private const float GeneValueFactor = 0.45f;

        /// <summary>平均单基因市值缓存。全表扫一次要几千次 GetStatValueAbstract。</summary>
        private static float averageGeneValue = -1f;

        public static float AverageGeneValue()
        {
            if (averageGeneValue >= 0f) return averageGeneValue;

            float sum = 0f;
            int n = 0;

            foreach (GeneDef gene in DefDatabase<GeneDef>.AllDefsListForReading)
            {
                if (gene == null) continue;

                // 有 biostat 加成的才算"能拿来卖钱"的基因，纯外观基因不该拉高估价。
                float v = gene.marketValueFactor;
                if (v <= 0f) v = 1f;

                sum += 100f * v;
                n++;
            }

            // 一条基因都没有（没装 BioTech）：按 0 处理，调用方会退回 def 市值。
            averageGeneValue = n > 0 ? sum / n : 0f;
            return averageGeneValue;
        }

        public static float EstimatedValuePerPackage(ThingDef def)
        {
            if (def == null) return 0f;

            return AverageGeneValue() * ExpectedGenesPerPack * GeneValueFactor;
        }

        /// <summary>
        /// 造一份可以交付的基因货。
        ///
        /// Genepack 和 Xenogerm 的 PostMake 行为**不一样**（反编译确认）：
        ///   Genepack.PostMake   → 自己调 GenerateGeneSet()，造出来就带基因
        ///   Xenogerm.PostMake   → 只做 CheckBiotech + 基类调用，**不生成基因**
        /// 所以异种胚必须在外面补一次，否则订单交付的全是空壳（装上去什么也没有）。
        ///
        /// 补 Genepack 走 Initialize(List&lt;GeneDef&gt;)；
        /// 补 Xenogerm 走 Initialize(List&lt;Genepack&gt;, xenotypeName, iconDef)，
        /// 它内部会把每个包里的基因并进自己的 geneSet。
        /// </summary>
        public static Thing MakeGeneThing(ThingDef def)
        {
            if (def == null) return null;

            Thing made = ThingMaker.MakeThing(def, null);
            if (made == null) return null;

            // PostMake 里 CheckBiotech 失败会自己 Destroy。已销毁的实例不能拿去塞货舱。
            if (made.Destroyed) return null;

            Xenogerm xenogerm = made as Xenogerm;
            if (xenogerm != null)
            {
                if (xenogerm.GeneSet != null && !xenogerm.GeneSet.Empty) return made;

                // 一个异种胚至少要有一个来源基因包。
                ThingDef packDef = GenepackDef();
                Genepack source = packDef == null ? null : MakeGeneThing(packDef) as Genepack;
                if (source == null || source.GeneSet == null || source.GeneSet.Empty)
                {
                    if (source != null) source.Destroy(DestroyMode.Vanish);
                    made.Destroy(DestroyMode.Vanish);
                    return null;
                }

                List<Genepack> list = new List<Genepack> { source };
                xenogerm.Initialize(list, null, null);

                // Initialize 只是把基因并进去，名字/排序和 GenerateGeneSet 结尾保持一致。
                if (xenogerm.GeneSet != null && !xenogerm.GeneSet.Empty)
                {
                    xenogerm.GeneSet.GenerateName();
                    xenogerm.GeneSet.SortGenes();
                    return made;
                }

                made.Destroy(DestroyMode.Vanish);
                return null;
            }

            Genepack pack = made as Genepack;
            if (pack == null) return made;

            if (pack.GeneSet != null && !pack.GeneSet.Empty) return made;

            // 走到这里说明 PostMake 没给基因（模组重写了 / GenerateGeneSet 返回空），补一次。
            GeneSet generated = GeneUtility.GenerateGeneSet();
            if (generated == null || generated.Empty)
            {
                made.Destroy(DestroyMode.Vanish);
                return null;
            }

            List<GeneDef> genes = new List<GeneDef>();
            foreach (GeneDef gene in generated.GenesListForReading)
            {
                if (gene != null) genes.Add(gene);
            }

            if (genes.Count == 0)
            {
                made.Destroy(DestroyMode.Vanish);
                return null;
            }

            pack.Initialize(genes);
            return made;
        }

        /// <summary>
        /// Genepack 的 def，懒查一次。
        ///
        /// 用 defName 而不是 ThingDefOf：ThingDefOf 里没有 Genepack 这个常量
        /// （它在 BioTech 里，加 DLC 前后字段表不同），GetNamedSilentFail 更稳。
        /// </summary>
        private static ThingDef defOfGenepack;

        private static ThingDef GenepackDef()
        {
            if (defOfGenepack == null)
            {
                defOfGenepack = DefDatabase<ThingDef>.GetNamedSilentFail("Genepack");
            }

            return defOfGenepack;
        }

        /// <summary>
        /// 这件货能不能塞进货舱。
        ///
        /// 基因包自带 tickerType=Rare（离开通电基因库会缓慢劣化），
        /// 交货时是塞进飞船货舱（ThingOwner），它一样会 tick。
        /// 这在 BioTech 里是原版行为（原版轨道商也卖基因包），不改。
        /// </summary>
        public static bool CanStock(ThingDef def)
        {
            return def != null && IsGeneCarrier(def);
        }

        /// <summary>塞货时用的堆叠上限：基因包 stackLimit 是 1，必须逐个造。</summary>
        public static int MaxCount(int stackLimit)
        {
            return stackLimit > 0 ? stackLimit : 1;
        }
    }
}
