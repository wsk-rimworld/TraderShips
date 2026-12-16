# 待办 / 验证清单

> 2026-11-07　版本 **1.8.1**（已发布）　部署 171 文件　创意工坊 ManifestID 3549964106088999483
> 2026-11-12　按玩家 feedback 重新编译并部署（DLL 从 `Assembly-CSharp 1.7.9805` 换成 `1.7.9810`），待复测
> 2026-11-13　版本升 **1.8.2**；VDF 去掉 description（steamcmd 解析中文长描述会崩）；**工坊尚未上传成功**

---

## 零、2026-11-12 玩家反馈（Steam，11 月 11 日 18:06）

玩家环境：原版 + Royalty/Biotech/Ideology/Anomaly，只前置 Harmony，无其他模组。

工作区 1.7 分支待复测：用 Harmony 3 打开原版通讯台的派系对话，检查包船菜单和原版选项。

反馈三件事：

1. **建筑规划里找不到贸易台**
2. **区域规划里的"着陆区扩展 / 清除"只能一格一格点，不能拉一片**
3. **开发者模式报错**：
   `Could not execute post-long-event action. Exception: System.AggregateException: ... (Could not load type of field 'TraderShips.Area_LandingZone+<LandingLocations>d__9:<indices>5__1' (4) due to: Expected reference type but got type kind 17)`

### 0.1 已经查实的（静态证据，见 `docs/2026-11-12-*.md`）

- [x] **DLL 与仓库源码一致**，不存在"包里的 DLL 是另一份命名空间"的情况。
      98 个 TypeDef 全是 `TraderShips.*`，`1.7/Patches/Designations.xml` 与
      `1.7/Defs/DispatchTower.xml` 里写的类名全部命中。
- [x] **DLL 的元数据是自洽的**：348 个字段 + 523 个方法签名全量解码，0 失败
      （`System.Reflection.Metadata` 直读）。
      `type kind 17` 不是签名写错了，是加载器把这份签名解析到运行时类型时出错。
- [x] **旧 DLL 引用的 `Assembly-CSharp` 是 1.7.9805.38275，本机游戏是 1.7.9810.32479**，
      差 5 个小版本。靠 `WaylithClr.LaxAssemblyBinding` 放行，但所有对游戏类型的引用
      都变成宽松绑定 —— 这条最可疑，已用当前游戏头文件重新编译。
- [x] **CLI 元数据头是 `1.1 / v4.0.30319`**，与创意工坊里 246 个 1.7 模组的分布一致，
      不是"编译目标太老"。
- [x] **拖拽的真实开关已从元数据读出来**：`Designator.DrawStyleCategory` →
      `DrawStyleDef.drawStyleType`。原版 `Designator_AreaHomeExpand` 在元数据里零成员，
      说明"能拖一片"不可能靠给设计器加成员实现。见 `docs/2026-11-12-designator-drag.md`。

### 0.2 待复测 / 待补证据

- [ ] 用新编译的 DLL（`md5 b63389e2…`，引用 `Assembly-CSharp 1.7.9810.32479`）实机验证：
      贸易台是否出现在"杂项"分类，两个设计器是否出现在"区域"分类，`AggregateException` 是否消失。
- [ ] 若报错仍在：让玩家在开发者模式导出完整日志（`Player.log`），
      确认他那台机器的 `Assembly-CSharp` 版本 —— 那是唯一能同时解释
      "类加载失败 + 贸易台不见 + 设计器异常"的输入。
- [ ] 若设计器出现但仍只能单格点：确认设计器面板上有没有那排
      直线/矩形/填充矩形按钮（`DrawStyle` UI）。没有 = `DrawStyleCategory` 没接上；
      有 = 拖拽运行时被 `CanDesignateCell` 拒了（"已是目标状态就返回 false"这条判据会打断擦边拖拽）。
- [ ] 需要根因时：在 `Area_LandingZone.LandingLocations()` 上做 A/B ——
      把迭代器改写成普通方法，`d__9` 状态机字段 `<indices>5__1` 随之消失。
      这是唯一能本地消除 `type kind 17` 的手段，但**属于绕过症状**，先确认根因再决定是否上。

### 0.2b 工坊上传阻塞（2026-11-13）

- [ ] `upload.bat` 跑到 steamcmd 那步报
      `src\vstdlib\keyvaluessystem.cpp (395) : Assertion Failed: CKeyValuesSystem::AddStringToPool: key name too long (1954 chars)`。
      登录走缓存凭据（`Logging in user 'rb3481141298' ... OK`），**崩溃发生在读 VDF 之后**。
- [x] 已定位算术：`1954 = 10122(文件字节) − 2×4084(名字上限)`，解析器用「剩余字节数」报错，
      起点落在 description 的中文段落里 → 疑似中文被按单字节读、整段被当成未闭合 token。
- [x] 已处置：VDF 去掉 `description`，整份文件纯 ASCII（`non-ascii bytes = 0`），
      changenote 改为英文双语并列；`preflight.py` 的「无 description」由 FAIL 降为 WARN。
- [ ] **待验证**：用新 VDF 再跑一次 `upload.bat`，确认出现本次新增的
      `Upload finished for workshop item 3828162134 : OK`。
- [ ] 若仍崩：换 steamcmd 旧版（当前 `1794425457`），或把 changenote 压到 200 字符以内再试。
- [ ] 上传成功后：新 ManifestID 写进本文件头部；`workshop-description.txt` 的文案手动贴回工坊页面
      （VDF 已不再覆盖简介）。

### 0.3 结论怎么来的

排查用的临时脚本（PE 元数据读取、`System.Reflection.Metadata` 签名审计、
VDF 结构自检）已在查完后删除，没有留在仓库里。下面这些结论可以直接复现：

- `[Reflection.AssemblyName]::GetAssemblyName('...\RimWorld\Assembly-CSharp.dll').FullName`
  → 游戏侧程序集版本
- 对 `1.7/Assemblies/TraderShips.dll` 同样调用 → 只能拿到自身版本，
  **编译时引用的 `Assembly-CSharp` 版本要看 DLL 的 AssemblyRef 表**；
  用任意 PE 元数据工具（如 `dotnet-ildasm`、ILSpy 命令行）看 AssemblyRef 即可
- 拖拽开关：`Assembly-CSharp` 里 `Verse.DrawStyleDef` 有 `drawStyleType` 字段，
  `Verse.Designator` 有 `DragDrawMeasurements` / `DrawStyleCategory` 两个 virtual 属性

---

## 一、已验证（用户游戏内实测）

- [x] 模组能被游戏识别（About.xml 多版本 + LoadFolders.xml）
- [x] 派系专属船型自动生成（每派系 9 主题 + 人才 + 奴隶）
- [x] 贸易台可建造、与通讯台同科技、造价正确
- [x] 好感定价、包船扣银
- [x] 反射读取原版 `StockGenerator_SingleDef` 现金区间
- [x] 每船 40 种货（食品 / 杂货 80），无同名变体
- [x] 「会购买的物品」按原版分类 / tradeTag 列出完整分类
- [x] 人才船买回来是殖民者、4 项技能 14~20 带热情
- [x] 奴隶船 10~18 人，买回来是奴隶
- [x] 拒绝赔偿扣好感 + 发信件通知
- [x] 只有殖民地小人 / 玩家炮塔打船才触发索赔
- [x] 击毁飞船掉落整船货物
- [x] 偷渡客无阵营、信件文案单行

## 二、已修复但**尚未实机复测**

这批是 2026-11-05 审查后集中修掉的，编译通过、部署完成，等一次游戏内回归。

### 资金安全

- [ ] **扣款校验实扣数**：`PaySilver` 改返回 `int`，包船 / 买船 / 赔偿三处都判 `paid < cost`
- [ ] **买船失败全额退款**：`MakeThing` 或 `GenSpawn` 抛异常时走 `RefundSilverTo`
- [ ] **`AvailableSilver` 口径统一**：不再取 HUD 计数的最大值，只算真正付得出的银

### UI 性能

- [ ] **贸易台窗口级缓存**：`silverCache` / `kindsCache` / `cashCache`，`PreClose` 清空
  - 改前：每帧每个可见船型各一次全图递归扫描 + 40~80 个生成器
  - 改后：整个窗口一次

### 行为修正

- [ ] **击毁改为先撒货后爆炸**：避免 30 点爆炸伤害烧掉刚掉落的货物与掉出的飞行员
- [ ] **偷渡客超时离场**：`pawn.mindState.exitMapAfterTick` 与信件超时同步，信件过期不再永久滞留
- [ ] **船名只拼一次**：`nameDecorated` 标记并序列化，不再出现「A · 杂货船 · 杂货船」
- [ ] **索赔框只关自己**：保存 `Dialog_NodeTree` 实例，通讯台对话同时开着时不会关错
- [ ] **已敌对 / 已消灭不再重复设关系**：避免每次击毁都刷一条状态变更

### 资源与存档

- [ ] **临时可读贴图销毁**：`MakeReadable` 的副本用完 `Object.Destroy`，不再跨读档累积
- [ ] **人船 pawn 队列超时清理**：5 天未成交就丢弃，`firstSeenTick` 随存档保存

### 启动期（P2）

- [ ] **`CollectItems` 全局池只算一次**：`EnsureTradeableGoods()` 懒加载缓存
- [ ] **`ThemeOf` 记忆化**：按 `shortHash`，同一件物品被多个派系重复分类时只算一次
- [ ] **分类关键字常量表**：七个 `Is*` 改传 `static readonly string[]`，`CatMatch` 去掉 `params`
- [ ] **半成品 def 自愈**：`BuildThemedKinds` 两阶段（先全构建再统一 Add），`SkipReason` 改为检查每个应有主题
- [ ] **重复 Add 防护**：Add 前 `GetNamedSilentFail` 判重

> 等价性由子代理在仓库外合成工程验证过（三组规模各 3000/2500/800 件物品）：逐派系「defName + 有序货单」签名 diff = 0，Add 顺序一致，二次 Generate 幂等，半套自愈后签名逐字相同。启动耗时 654→171 / 248→62 / 37→11 ms。

---

## 二·五、1.8.1 新增（尚未实机）

### 独立商船兼容（1.8.1 追加）

- [ ] **贸易台左栏顶部「独立商船」**：列出其它模组的无派系轨道商船（如 Misc.Robots 的 `AIRobotsTrader`）
  - 判据：装上 Misc.Robots 后该行有数字，点进去能呼叫、船会来、卖的是机器人相关货
  - 判据：没装任何此类模组时显示"没有可呼叫的独立商船"而不是裸键名
  - 判据：搜索派系名时这一行消失
- [ ] **随机来船不再被我们的 1500 条船型淹没**：三组按 sqrt(数量) 加权
  - 判据：连触发几次，独立商船与其它模组船型都有机会出现
- [ ] **独立商船船东提示**：详情页有黄字说明"由随机非敌对派系派遣，得罪了算它头上"

### 新功能

- [ ] **预订货物**：贸易台 → 预订货物… → 选货填数量 → 付 10% 定金 → 3 天后到货
  - 判据：到达的船里确有订的货、数量对；同派系同船型的多个订单合成一艘船
  - 判据：停靠位满时不丢单（顺延），定金不退
  - 判据：不可堆叠物品（家具）数量被夹在 5 以内
- [ ] **家具船 / 所有船过滤会 Tick 的建筑**：不再出现 VFEMedieval 蜂房那类
  - 判据：启动日志（开发者模式）有 `skipped ticking building`，且不含普通床/桌/雕塑
  - 复测：两个使用同一建筑类的 Def，各带不同组件；有自定义间隔 Tick 的建筑应被过滤。
- [ ] **随机飞船不再连续同派系**：连触发几次，派系应当变化
- [ ] **落点失败不再假成功**：整张图都放不下时才失败，且不扣钱
- [ ] **着陆区被堵时自动改降**：先试着陆区 → 信标 → 殖民地附近空地 → 全图扫描，
      每一步都用「整艘船 size 格是否全空」校验，不再因为单格合法而 GenPlace 失败

### 本轮修复（审查发现）

- [ ] LandShip 失败时不再"扣了钱提示已抵达"
- [ ] 订单退款落点改为殖民地附近；放不下时保留订单而不是销毁银两
- [ ] 订单从扣定金到入库之间异常会全额退款
- [ ] Quest 里船落不下来时任务结束而不是卡死
- [ ] 反射判定 Tick 时处理同名重载（原来会 AmbiguousMatchException 导致整批船型退化）
- [ ] 贸易台 / 预订窗口的每帧重绘优化（滚动裁剪、只画焦点输入框、缓存截断与 tooltip）

---

## 三、本轮测试（单轮，按顺序做）

> 覆盖 1.8.0 的 15 条修复 + 1.8.1 的 3 个新功能 + 9 条审查修复。
> 一个挂了就停下来记下编号，不用继续。
>
> **2026-11-06：用户指示跳过实机验证直接发布 1.8.1。**
> **2026-11-06 21:17 首次上传尝试失败** —— 不是代码问题，是网络：
> steamcmd 登录成功，但 `fastly-partner.cdn.steampipe.steamcontent.com` 的 manifest
> 下载失败（`Failed to download manifest ... (request failed)`）。
> 同时 GitHub / Steam 的 HTTPS 全部不通（cloudflare 通），代理 7890 也未生效。
> 代码、VDF、预检都已就绪，网络恢复后重跑 `upload.bat` 即可。
> 下面这些条目仍然是"未验证"状态 —— 它们只是被跳过，不是被测过。
> 后续若有人反馈问题，优先从这份清单里对照定位。

### 第 0 步：启动（30 秒，先看这个）

| # | 操作 | 判据 |
| --- | --- | --- |
| 0.1 | 启动游戏，日志搜 `Generated .* themed trade ships` | 派系数与之前一致（约 54），无异常 |
| 0.2 | 日志搜 `TraderShips` 过滤 ERROR | 0 条 |
| 0.3 | 开发者模式，日志搜 `skipped ticking building` | 有若干条；**不应**出现 DoubleBed / Table / Sculpture 这类普通家具 |

### 第 1 步：资金（最高优先级，全在这里出过错）

| # | 操作 | 判据 |
| --- | --- | --- |
| 1.1 | 贸易台呼叫一艘船 | 银两按价扣除，**没有** `Underpaid` 消息 |
| 1.2 | 把银两放进运输舱，再买船（8000 银） | **不该白送**：要么正常扣款出货，要么提示银不够 |
| 1.3 | 打船到 60% → 付赔偿，付钱途中把银搬走 | 提示银不够、船**不走**（不该"赔了钱"其实没赔） |
| 1.4 | 着陆区用建筑**完全堵死**，再付费呼叫 | 船会**自己在地图上另找空地降落**（不再直接失败）；只有整张图都腾不出空间才报失败 |

### 第 2 步：击毁与对抗

| # | 操作 | 判据 |
| --- | --- | --- |
| 2.1 | 击毁一艘飞船 | 地面货物一件不少（开发者日志 `dropped N/N`，两数相等） |
| 2.2 | 同上，看掉落的货 | **没有被爆炸烧掉**（先撒货后爆炸） |
| 2.3 | 反复击毁同一**已敌对**派系的船 | 不重复刷「转为敌对」消息 |
| 2.4 | 通讯台对话开着时触发索赔 → 点「拒绝」 | 关的是索赔框，通讯台还在 |

### 第 3 步：预订货物（新功能，重点）

| # | 操作 | 判据 |
| --- | --- | --- |
| 3.1 | 贸易台 → 预订货物… → 选 2 种可堆叠货、各填数量 → 确认 | 扣 10% 定金（最低 100），提示 3 天后到达 |
| 3.2 | 等 3 天 | 来一艘该派系的船，**货单里有订的货且数量正确** |
| 3.3 | 同一派系连下两个同主题订单 | **只来一艘船**，两批货都在船上 |
| 3.4 | 订一件不可堆叠的家具 | 数量被夹在 5 以内，船上数量正确 |
| 3.5 | 把停靠位占满（设 `maxLandedShips` = 1 并先叫一艘）后再等订单 | 订单**不丢**、定金不退、顺延一天 |
| 3.6 | 银两不足以付定金时点确认 | 提示银不足，不扣钱、不建单 |
| 3.7 | 开预订窗口，在搜索框输入货物名的一部分 | 列表实时过滤，右侧显示 `显示 M / N`；点 `×` 清空后恢复全表 |
| 3.8 | 搜索状态下勾完货，再把搜索词改成把那一行过滤掉，然后确认 | 订的那件货**仍然下单**（Confirm 扫的是全目录，不是可见行） |
| 3.9 | 选一个装了 Odyssey 的派系，开预订窗口 | 目录里能看到原版 `Orbital_*` 商船卖的货（例如 `component`、`medicine`） |
| 3.10 | 订 `genepack`（装了 BioTech 才会出现） | 单价远高于 100 银；到货后船上是**带基因**的基因包，不是空壳 |
| 3.11 | 基因包数量填 9999 | 被夹在 20 以内，到货数量正确 |

> 3.7~3.11 是 2026-11-29 新增「搜索框 + 基因商货物」的验收项，**全部待实机测**。

## 二·七、2026-11-29 预订货物：搜索框 + 基因商货物（已改，未测）

需求：预订货物窗口加搜索框；把 Gene Trader 的商船货接进来。

### 改了什么

| 文件 | 改动 |
| --- | --- |
| `Source/VanillaTraderKinds.cs`（新） | 反射读原版 `StockGenerator_SingleDef.thingDef`，建「船型 → 可预订货」旁表；懒建，不动原版 def |
| `Source/GeneShipping.cs`（新） | 判基因容器、造带基因的实例、按基因含量估价 |
| `Source/Dialog_OrderGoods.cs` | 搜索框（过滤 + 清空 + 计数）、`lines`/`visible` 双列表、基因货独立条目、`Confirm` 加空单退款闸 |
| `Source/GameComponent_ShipOrders.cs` | 基因货逐个造实例；`Stocks()` 也问旁表；交付/退款改「先标记后统一摘表」 |
| `Source/FactionShipGenerator.cs` | `Generate()` 末尾调 `VanillaTraderKinds.EnsureAll()` |
| `Languages/*` | 新增 4 个 key（搜索占位、命中计数、无匹配、基因说明） |

### 审查发现并已修

- **P0** `DeliverDueOrders` 在遍历 `orders` 时 `orders.RemoveAll` / `RefundAndDrop → RemoveAt`，下标失效会漏掉剩余的到期订单（表现为"钱扣了船不来"）。改为 `completed` / `dropped` 两个待删表，本轮末尾 `FlushDropped()` 统一摘。
- **P0** `VanillaTraderKinds` 原本在静态构造器里 `EnsureAll()`，那时 `TraderShipsAuto_*` 还没注册进 `DefDatabase`，本模组自己的船会漏。改为懒建 + `Generate()` 末尾补一遍。
- **P1** `def.uiIcon` 可能不是 `Texture2D`，`DrawTextureFitted` 对非 `Texture2D` 每趟 new 包装且不释放 → 400 行持续显存泄漏。新增 `SafeIcon()` 只接受 `Texture2D`，否则走灰框。
- **P1** `DrawSearchBar` 每帧 `Translate` + 两次 `Named()` → 计数文本改在 `RebuildVisible` 里算一次，存 `hitsLabel`。
- **P1** `CanShip` 建表时对每件原版商品 `MakeThing` + `Destroy`（1000~2000 次），改为纯静态判据（`category` / `stackLimit` / `texPath`）。

### 记为误报（不要再修）

- 「`Truncate` 的全局缓存会常驻 400+ 字符串」：窗口一关 `Line` 对象就没人引用，`GenText` 那份缓存是原版行为，本模组不背这个改动。
- 「`RebuildVisible` 每键全表 400 行 `IndexOf` 太慢」：单次重建 < 0.5ms，且只在按键时发生，改成缓存小写会多 400 份常驻字符串，不划算。
- 「`EstimatedValuePerPackage` 在每帧路径里」：`MakeGeneLine` 只在构造期调用，`AverageGeneValue()` 有缓存，不是每帧。

### 第 4 步：行为细节

| # | 操作 | 判据 |
| --- | --- | --- |
| 4.1 | 叫一艘船后放着不管，等偷渡客信件超时 | 偷渡客会自己走出地图 |
| 4.2 | 同一艘船连续交易后看船名 | 只拼一次船型（不出现「A · 杂货船 · 杂货船」） |
| 4.3 | 连续触发几次随机来船 | 派系**不应连续重复** |
| 4.4 | 人才船买人 / 奴隶船买人 | 前者殖民者、后者奴隶（不能回归） |

### 第 5 步：UI 与性能（体感）

| # | 操作 | 判据 |
| --- | --- | --- |
| 5.1 | 打开贸易台 | 不卡顿；鼠标停在船型上有 tooltip，滚动流畅 |
| 5.2 | 打开预订窗口（40~440 行） | 滚动**不卡**；点数量框能编辑，点别处能退出编辑 |
| 5.3 | 对比启动速度 | 应比 1.8.0 快（CollectItems 全局池只算一次） |

### 第 6 步：收尾

| # | 操作 | 判据 |
| --- | --- | --- |
| 6.1 | 切语言到英 / 繁 / 西 | 无 `TraderShipsXXX` 原始 key |
| 6.2 | 存档 → 退出 → 再进 | 订单还在、船舶状态正常、无报错 |
| 6.3 | 旧存档加载 | 不报错 |

---

## 四、设置项生效时机

**立即生效**（每次调用时读 settings）：

- `disableOrbital` / `requireCommsConsole` / `enableQuests`
- `enableShipRequest` / `shipRequestSilverCost` / `shipRequestRequireAlly`
- `shipRequestCooldownDays` / `maxLandedShips` / `shipArrivalIntervalDays`
- `stowawayChancePercent` / `stowawayStayDays`
- `shipStayDays`（**仅影响之后生成的船**）

**必须重启**：

- `autoFactionShips` —— 只在 `[StaticConstructorOnStartup]` 里跑一次
- `bakeShipGraphics` —— 已生成的船有 `bakeAttempted` 缓存
- `colors` / 饱和度 / 明度 —— 只在 `CreateSprite` 时读，已生成的船不重抽

---

## 五、已知限制（不修）

| 现象 | 原因 |
| --- | --- |
| 落地动画看不到船体，只有影子 | `ShipJob_FlyAway` 只在离场时 `Contents.SetShuttle`，进场时为空；要改得 Harmony 拦 `ShipJob_Arrive` |
| 旧存档的船按旧时间离场 | 存档里存的是旧 `ticksUntilDeparture`，新设置不回溯 |
| 中途移除模组会报错 | `OrbitalTraderArrival.workerClass` 指向本模组，属不可逆引用 |
| 存档里已存在的船点「拒绝」不扣好感 | 那些船没有 `ownerFaction` 字段（1.8 才加） |
| 会自己 Tick 的建筑不再出现在任何船上 | 1.8.1 起过滤「自己声明 Tick」或「挂着会 Tick 的 ThingComp」的建筑；代价是个别模组的功能性建筑买不到了 |

---

## 六、待决策

- [ ] **家具船是否也过滤可搬运建筑** —— 人船已经过滤了（避免模组建筑 Tick 报错），家具船还留着，因为它的主题就是卖家具
- [ ] **好感被下限截断时的行为** —— 好感已 −100 时选「拒绝」，扣除 0，现在只发「已无法更差」信件然后船飞走。是否改成直接转敌对？（当前：保持现状）
- [ ] **贸易台加主题筛选下拉框** —— 现在 40~80 条列表较长，可加「只看武器船」这类过滤
- [ ] **preview.png 尺寸** —— 当前 533×300，创意工坊建议 ≥640×360

---

## 六·五、1.8.1 独立商船审查修复（已改，未测）

- [x] 呼叫独立商船必崩：`faction.lastTraderRequestTick` 在 faction 为 null 时空引用，
      且发生在船已落地、钱已扣之后，异常被 catch 吞掉 → 窗口不关、可重复扣款
- [x] 缺键 `TraderShipsDispatchStandaloneEmpty`（4 语言已补）
- [x] 排除 Core 的原版 `Orbital_*`：没装 Odyssey 时它们 faction 为 null，会冒充独立商船
- [x] commonality 全为 0 时返回 null → 整次来船静默失败；改为兜底极小权重
- [x] 独立商船不再清空"防连续同派系"记忆
- [x] 独立商船页背景重复绘制（更暗）
- [x] 左栏行宽与派系行不对齐、溢出被 `Mathf.Max` 藏起来
- [x] `Factions()` 每帧四层 LINQ → 脏标记缓存
- [x] 两个列表滚出视野的行不再绘制
- [x] `CanSpawn` 每次来船对数千条 def 重复扫派系与重建殖民者列表 → 按 tick 缓存

---

## 六·五·补、发布后待办

- [ ] **本次发布按用户指示跳过了实机验证** —— 下面所有「已修复但未复测」条目仍是未验证状态
- [ ] 请反馈"蓝图缺取消按钮"的玩家更新后重试；仍有问题需截图
- [ ] Fantasy Biotech 的 workerClass 冲突（用户暂缓修复）
- [ ] 若后续有 bug 反馈，优先对照第二节清单定位

## 六·六、待确认的玩家反馈

- [ ] **「蓝图没有取消建造按钮」**（英文用户反馈）
  - 已核查：`Building_TradeDispatch` 未重写 `GetGizmos`，def 未覆盖 `blueprintClass`，
    日志无蓝图相关报错。从代码看应有原版默认按钮。
  - 需对方确认是「命令栏完全没出现」还是「缺取消这一项」，最好给截图
- [x] **贸易台缺少 `passability` / `pathCost` / `fillPercent`**（顺手修）
  - 原来 `BuildingBase` 默认 `Impassable`，贸易台是实心墙；已对齐原版通讯台的 `PassThroughOnly`

## 六·七、已知模组冲突

- [ ] **Fantasy Biotech（`vr.fantasy.biotech`）与我们的 workerClass 冲突**
  - 两边都改写 `IncidentDef[OrbitalTraderArrival]/workerClass`（JSON 里注意转义）
  - 当前加载顺序 FB 在后（ModsConfig 第 465 行 vs 我们第 375 行），所以它生效，
    **我们的「随机来船」被顶成原版轨道商船 + 它的英文信件**
  - 影响面：只有随机来船；贸易台呼叫 / 包船 / 买船 / 预订全部正常
  - 修法：把 Trader ships 排到 Fantasy Biotech 之后，或在 `About.xml` 里加 `loadAfter`

## 七、审查中已剔除的误报

子代理报告里经核实不成立、**不要再修**的：

| 结论 | 实际 |
| --- | --- |
| `TraderKindDef.canTrade` 默认 true 会抛异常 | 全仓库 `canTrade` 零命中，字段不存在；交易实测正常 |
| 坠落物无 `isEdifice` 导致船消失 | 用 `SkyfallerMaker.MakeSkyfaller` 显式持有，落船实测正常 |
| 卖 pawn 会复制 | 买人实测正常；`LandedShip` 未覆盖 `GiveSoldThingToTrader`，走的是 `TradeShip` 基类实现 |
| Sprite setter 参与序列化 | 读档路径不走 setter |
| 存档体积膨胀 | Thing 走 Scribe 引用表；2 艘 ≈ 8KB |
