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

### 4. DT_ACD_NETWORK_NAME

- Definition key/hash：2866333320（`0xAAD8C688`）
- 类型：basic
- 大小：8 字节
- `basic_definitions/!DT_ACD_NETWORK_NAME.aad8c688.yml` 明确给出：偏移 `0x0` 为 `value`，类型 `int64_t`；偏移 `0x8` 为 `null or eof`（`DT_NULL`）。

因此它不是一个未解释的 8 字节块，而是一个 64 位有符号整数值。不要把它直接等同于当前 ACD 对象池中的 32 位 ACD ID：两者宽度不同，且目前没有数值对应、编码转换或对象映射证据。这里的 `int64_t` 只确认存储类型，不足以单独说明该值的业务语义。

### 5. ItemDefinition 是模板定义，不是实例

- Definition key/hash：3118959544
- 类型：complex
- 大小：616 字节
- 已核对字段包括 snoActor、snoItemType、snoBaseItem、snoPower、词缀、插槽和物品显示/使用配置等。
- 该结构描述物品定义数据，没有找到可直接认作单件物品实例 UUID 的成员。

因此 ItemDefinition / SNO 应继续作为模板身份使用，不应被误认为某一件装备的唯一实例 ID。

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

## 补充线索：聊天物品链接中的唯一标识

公开资料提供了另一条可能直接观察物品标识的路径：

- 2023 年的技术文章记录，Diablo IV 物品聊天链接的 URI 形式类似 `[ITEM NAME](d4://Item.UniqueIdentifier)`。该文章作者说明这是通过游戏聊天/客户端行为观察到的格式；它没有证明 URI 中的标识就是 Online_UUID。来源：https://blog.hypn.za.net/2023/03/25/diablo-4-chat-icons-and-colours/ 。
- 2024 年 Reddit 社区报告称，在聊天输入框中先输入左方括号、再插入物品链接并删除前面的字符，可以在输入内容中看到链接代码及 UID。该方法属于社区观察，尚未在当前游戏版本复现。来源：https://www.reddit.com/r/diablo4/comments/1c60hvq 。

这提供了一个低成本的候选实验：在聊天输入框中插入一件测试装备的链接，只查看未发送的草稿内容，记录 d4://Item. 后面的标识；对同一件装备在不同位置重复读取，再与另一件同模板装备比较。

证据边界：聊天链接 URI 中的 UniqueIdentifier / UID 可能与 Online_UUID 有关，但目前没有证据证明两者是同一字段、同一编码或同一生命周期。不能将 URI 标识直接命名为 Online_UUID。

## TODO

- [ ] 找到 Online_UUID 在真实物品生成/获取过程中的实际值，确认 GeneratorToItemResponseMessage.tItemId 是否就是物品实例 ID。
- [ ] 查明 GetInventoryLocationMessage 的真实调用场景，以及响应中的 annItem 如何映射到 ACD / RActor。
- [ ] 调查 DT_ACD_NETWORK_NAME 的运行时含义，确认它与 ACD Pool ID 的关系，不能预设相等。
- [ ] 寻找 UUID 在客户端内存中的持有位置或缓存结构；协议序列化偏移不能代替运行时结构偏移。
- [ ] 设计同一件装备跨背包、仓库、地面状态的连续追踪，比较 UUID、ANN、ACD ID、RActor ID 的变化；实验前先确定可读取的 UUID 来源。
- [ ] 将 UUID 与现有七条 TRS_sets51 候选 ACD 记录关联，判断它能否区分逻辑物品实例与运行时对象副本。