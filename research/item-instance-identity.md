# Diablo IV 物品实例身份研究

> 研究日期：2026-12-25
> 当前主线：寻找装备物品实例的稳定身份标识，并追踪它与 ACD / RActor 运行时对象的关联。
> 本文记录静态定义中已核对的结构事实；协议字段的实际运行时语义仍需动态验证。

## 研究摘要

在 d4data 的 definitions.json 中发现明确的物品 ID 字段 tItemId，类型为 Online_UUID。该类型长度为 16 字节，由两个 64 位成员 data1、data2 组成。

GetInventoryLocation 协议呈现出一条重要关联链：

Online_UUID (tItemId) → GetInventoryLocationMessage → GetInventoryLocationResponseMessage → tInvLocationData + annItem (DT_ACD_NETWORK_NAME)。

这为物品逻辑身份与客户端 Actor 网络对象之间提供了协议层调查入口。它是目前最有价值的实例身份候选，但尚未证明 UUID 在装备跨背包、仓库、地面等状态变化时保持不变，也尚未证明它存在于当前采集的 ACD 原始内存记录中。

## 已核对的结构事实

数据来源：Ave2353661/d4data 仓库 master 分支 definitions.json。

### 1. Online_UUID

- Definition key/hash：4121727419
- 类型：complex
- 大小：16 字节
- data1：偏移 0，64 位
- data2：偏移 8，64 位

该类型并非只用于物品。定义中还将它用于 PlatformAccount.m_uuid、邮件消息的 idMail 和 TraceMessage.tTraceId。因此 Online_UUID 是通用 UUID 类型；物品身份的证据来自具体字段名 tItemId，不能仅凭类型名称断言它专属于物品。

### 2. GeneratorToItem 请求与响应

GeneratorToItemMessage：
- Definition key/hash：1900436670；大小：1044 字节。
- tHeader：偏移 0，RequiredRequestMessageHeader。
- usItemGenerator：偏移 20，DT_CHARARRAY。

GeneratorToItemResponseMessage：
- Definition key/hash：959143181；大小：48 字节。
- tHeader：偏移 0，RequiredResponseMessageHeader。
- tItemId：偏移 24，Online_UUID。
- ann：偏移 40，DT_ACD_NETWORK_NAME。

结构名称和字段布局表明，物品生成响应携带 tItemId。这是追查物品创建/生成登记过程的优先入口。但目前只有协议定义，尚未观察真实生成过程中的消息内容。

### 3. GetInventoryLocation 请求与响应

GetInventoryLocationMessage：
- Definition key/hash：3101063468；大小：40 字节。
- tHeader：偏移 0，RequiredRequestMessageHeader。
- tItemId：偏移 24，Online_UUID。

GetInventoryLocationResponseMessage：
- Definition key/hash：3130001275；大小：52 字节。
- tHeader：偏移 0，RequiredResponseMessageHeader。
- tInvLocationData：偏移 24，InventoryLocationMessageData。
- annItem：偏移 44，DT_ACD_NETWORK_NAME。

InventoryLocationMessageData：
- Definition key/hash：1542498662；大小：20 字节。
- annContainer：偏移 0，DT_ACD_NETWORK_NAME。
- eSlot：偏移 8，DT_ENUM。
- pt：偏移 12，DT_BCVEC2I。

这组结构说明：查询使用 Online_UUID 作为 tItemId，响应同时提供容器/槽位/格子位置以及一个 annItem。因此它可能把逻辑物品 ID 与 ACD 网络对象标识联系起来。实际含义、生命周期和是否一一对应仍需验证。

### 4. annItem 是多种物品操作消息共用的网络对象标识字段

进一步交叉核对 definitions.json 中所有名称包含 Item / Inventory 的消息定义后，发现 `DT_ACD_NETWORK_NAME` 并非只出现在物品位置查询中，而是被大量物品操作消息用来指定操作对象：

- `InventoryRequestMoveMessage`：`annItem` 位于偏移 16；`tLocation` 位于偏移 24。
- `InventoryRequestQuickMoveMessage`：`annItem` 位于偏移 16，`annOwner` 位于偏移 24。
- `InventorySplitStackMessage`：`annItem` 位于偏移 16。
- `InventoryStackTransferMessage`：`annItemSrc` 位于偏移 16，`annItemDest` 位于偏移 24。
- `InventoryRequestUseMessage`：`annItemToUse` 位于偏移 16。
- `InventoryRequestSocketMessage`：`annItemToSocket` 位于偏移 16，`annItemToSocketInto` 位于偏移 24。
- `EnchantAffixMessage`、`TemperItemMessage`、`MasterworkItemMessage`、`ModifyItemMessage`：均包含位于偏移 16 的 `annItem`。
- `GeneratorToItemResponseMessage`：响应同时包含 `tItemId`（偏移 24，`Online_UUID`）和 `ann`（偏移 40，`DT_ACD_NETWORK_NAME`）。

这组交叉引用提供了比单个位置查询更强的静态证据：协议在移动、快速转移、拆分堆叠、堆叠转移、使用、镶嵌、重铸/制作等操作中，反复通过 ANN 类型字段指定物品对象；而生成响应结构同时返回 UUID 与 ANN 两种不同类型的标识。

**当前可确认的结论仅限协议层：**
1. `annItem` / `annItemSrc` / `annItemDest` 等字段使用 `DT_ACD_NETWORK_NAME`，是协议操作物品对象时使用的网络名称/引用字段。
2. `GeneratorToItemResponseMessage` 同时携带 `tItemId : Online_UUID` 和 `ann : DT_ACD_NETWORK_NAME`，说明生成响应中存在两种不同类型的标识。
3. 这支持将 `Online_UUID` 与 ANN 作为两条不同层级的身份线索继续追踪，但**尚不能证明** UUID 是永久物品 ID、ANN 是 ACD ID，或二者存在一一映射。
4. 上述偏移均为序列化消息内偏移，不是客户端堆内存偏移。

### 5. DT_ACD_NETWORK_NAME

- Definition key/hash：2866333320（`0xAAD8C688`）
- 类型：basic
- 大小：8 字节
- `basic_definitions/!DT_ACD_NETWORK_NAME.aad8c688.yml` 明确给出：偏移 `0x0` 为 `value`，类型 `int64_t`；偏移 `0x8` 为 `null or eof`（`DT_NULL`）。

因此它不是一个未解释的 8 字节块，而是一个 64 位有符号整数值。不要把它直接等同于当前 ACD 对象池中的 32 位 ACD ID：两者宽度不同，且目前没有数值对应、编码转换或对象映射证据。这里的 `int64_t` 只确认存储类型，不足以单独说明该值的业务语义。

### 6. ItemDefinition 是模板定义，不是实例

- Definition key/hash：3118959544
- 类型：complex
- 大小：616 字节
- 已核对字段包括 snoActor、snoItemType、snoBaseItem、snoPower、词缀、插槽和物品显示/使用配置等。
- 该结构描述物品定义数据，没有找到可直接认作单件物品实例 UUID 的成员。

因此 ItemDefinition / SNO 应继续作为模板身份使用，不应被误认为某一件装备的唯一实例 ID。

## ACD 680 字节记录中的 ItemDefinition SNO 对应

本节基于 d4-assist 的 `FakeLiKui-Raw-20261225` 扫描文件，以及 d4data master 中的 ItemDefinition / ActorDefinition 交叉核对。

### 已验证的对应样本

**无限法衣（ItemDefinition SNO 418017）**

- d4data 文件：`Chest_Unique_Sorc_002.itm.json`。
- `__snoID__ = 418017`，`snoActor.__raw__ = 226199`。
- 对应 ActorDefinition：`TRS_sets51.acr.json`，`__snoID__ = 226199`。
- 扫描中 ACD `0x00080002`、`0x00080003`、`0x00080004`、`0x00080005`、`0x0018005E` 的 `Actor_SNO = 226199`。
- 这五条记录的 `Offset_064 = 49E16006`；从记录偏移 `+0x65` 开始的三个字节为 `E1 60 06`，按 24 位小端序还原为十进制 `418017`。

**独立交叉样本：1HFocus_Legendary_Generic_004**

- d4data 文件：`1HFocus_Legendary_Generic_004.itm.json`。
- `__snoID__ = 1305069`，`snoActor.__raw__ = 554814`。
- 对应 ActorDefinition：`offHandsSorc_uniq04.acr.json`，`__snoID__ = 554814`。
- ACD `0x00100166` 与 `0x0010018B` 的 `Actor_SNO = 554814`，`Offset_064 = 49EDE913`。
- 从 `+0x65` 开始的三个字节为 `ED E9 13`，按 24 位小端序还原为 `1305069`。

### 当前结论与边界

1. 在上述两组独立样本中，ACD `+0x50` 的 Actor SNO 与 ItemDefinition 的 `snoActor` 一致；ACD `+0x65..+0x67` 的三个字节又与 ItemDefinition `__snoID__` 一致。这是 ACD 记录内物品定义编号的交叉验证证据。
2. d4data 的 ItemDefinition 属于 SNO group 73，因此组编号十进制 73 即 `0x49`。两组样本的 `Offset_064` 四字节均符合 `[SNO group byte][24-bit little-endian SNO id]`：`49 E1 60 06` = group 73 / Item / SNO 418017；`49 ED E9 13` = group 73 / Item / SNO 1305069。这与 `DT_SNO` 的 4 字节总长度相符，并且在两种独立 ItemDefinition 上均得到交叉验证。
3. 对本次 336 条 ACD 扫描记录统计：302 条 `Offset_064` 以 `49` 开头，且这 302 条的 RActor ID 全为 `0xFFFFFFFF`；另有 1 条以 `4A` 开头且有有效 RActor ID，33 条为 `FFFFFFFF` 且有有效 RActor ID。单独的 `4A` 记录暂不解释，不能仅凭首字节推断其组语义。
4. `418017` 是 ItemDefinition 的模板编号，不是单件装备的唯一实例 ID。五条不同 ACD 记录都携带相同的 `418017`，正说明它只能识别物品定义/种类，不能区分五件同类型装备。
5. 同一 Actor SNO `226199` 还被另一 ItemDefinition `Chest_Unique_Sorc_100_x2.itm.json`（SNO `2587855`）引用，进一步说明 Actor SNO 本身也不能代替 ItemDefinition SNO。
6. `DT_SNO` 的静态基本类型定义为 4 字节 `uint32_t`。本次已验证的 Item 组 SNO 在 ACD 中呈现为 1 字节组编号 `0x49` + 3 字节小端 SNO id；该组合解释适用于本次两个已交叉核对的 ItemDefinition 样本。其他 SNO 组的字节布局仍需独立验证。
7. 因此，`+0x65..+0x67` 可作为本批样本的 ItemDefinition SNO 定位线索，但不能作为装备实例身份证。实例身份仍需继续追查 `Online_UUID`、ANN 或其他实例级凭据。

## 与现有 ACD / RActor 研究的关系

已知运行时观察：
- 装备在背包或仓库时，ACD 的 RActor ID 为 0xFFFFFFFF。
- 从背包丢到地面后，ACD ID 会变化，同时出现有效 RActor 关联。
- 这说明 ACD ID 和 RActor ID 属于运行时对象/关联层，不能直接作为跨状态永久物品身份证。
- 当前 d4-assist 的读取器实现了 ACD 与 RActor 对象池读取，没有独立的 Item 实例读取器。

新的研究假设：
- Online_UUID 可能代表逻辑物品身份。
- DT_ACD_NETWORK_NAME / annItem 可能代表该物品当前对应的 Actor 网络对象。
- 同一物品在状态切换时，逻辑 UUID 可能保持不变，而 ACD ID、RActor ID 或 ANN 可能重新绑定或变化。

以上是待验证假设，不是已确认结论。

## 证据边界与禁止误用

1. 目前证实的是 d4data 协议定义中存在 tItemId : Online_UUID，不是已经从客户端内存中读到了该 UUID。
2. Online_UUID 是通用 16 字节类型；只有结合 tItemId 字段名和对应消息结构，才能将它列为物品身份候选。
3. GeneratorToItemResponseMessage 的名称暗示生成响应，但尚未通过真实消息捕获验证其触发时机及服务端语义。
4. GetInventoryLocationResponseMessage.annItem 是 DT_ACD_NETWORK_NAME，不能未经验证就等同于 ACD Pool ID、RActor ID 或 Item_Bound_To_ACD。
5. 协议结构偏移是序列化消息布局，不是客户端堆内存对象偏移；不能把消息偏移直接拿去扫描 ACD。
6. 不以 Seed、属性差异、ACD ID、RActor ID、容器位置或未验证偏移字段判断装备真假。
7. ACD +0xC0、+0xC4、+0xC8 仍按用户指定保持未验证字段，不纳入本主线身份判定。

## 资料来源

- d4data definitions.json（master）：https://github.com/Ave2353661/d4data/blob/master/definitions.json
- d4-assist research/client-memory.md（feature/acd-memory-workbench）：https://github.com/Ave2353661/d4-assist/blob/feature/acd-memory-workbench/research/client-memory.md
- 本轮核对基于 definitions.json 中对应 definition key/hash 和字段列表。

## TODO

- [ ] 找到 Online_UUID 在真实物品生成/获取过程中的实际值，确认 GeneratorToItemResponseMessage.tItemId 是否就是物品实例 ID。
- [ ] 查明 GetInventoryLocationMessage 的真实调用场景，以及响应中的 annItem 如何映射到 ACD / RActor。
- [ ] 调查 DT_ACD_NETWORK_NAME 的运行时含义，确认它与 ACD Pool ID 的关系，不能预设相等。
- [ ] 寻找 UUID 在客户端内存中的持有位置或缓存结构；协议序列化偏移不能代替运行时结构偏移。
- [ ] 设计同一件装备跨背包、仓库、地面状态的连续追踪，比较 UUID、ANN、ACD ID、RActor ID 的变化；实验前先确定可读取的 UUID 来源。
- [ ] 将 UUID 与现有七条 TRS_sets51 候选 ACD 记录关联，判断它能否区分逻辑物品实例与运行时对象副本。