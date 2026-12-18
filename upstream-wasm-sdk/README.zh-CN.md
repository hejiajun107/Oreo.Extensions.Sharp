# VERA20K Wasm SDK

[English](README.md) | [简体中文](README.zh-CN.md)

[VERA20K](https://github.com/YuriPlanet/vera20k) Wasm 扩展模块的 SDK 和示例模块。

Mod 或地图可以带两种 WebAssembly 模块：

- **`rules.wasm`，模拟模块**：在每个玩家的机器上随对局同步运行。它读取游戏状态、响应事件，并且只通过游戏自己的规则改变游戏：动作、属性写入、修正值、单位任务、电脑所属方的命令和触发动作。
- **`ui.wasm`，客户端模块**：只在本机运行，每画一帧运行一次。它往对局界面里加按钮、文字、图片和进度条，移动镜头，并向自己的模拟模块发送请求。

两种模块都运行在沙箱里，没有文件、网络和时钟。引擎和设计（[RFC 0001](https://github.com/YuriPlanet/vera20k/blob/main/docs/zh-CN/rfcs/0001-wasm-extension-modules.md)）在 vera20k 仓库；本仓库放的是写模块要用的东西。

接口还是预览版：1.0 之前名字和编号还可能改。模块需要更新的接口时，游戏会告诉玩家。

## 目录

| 路径 | 内容 |
| --- | --- |
| [`rust/vera20k-sdk/`](rust/vera20k-sdk) | Rust SDK（`no_std` crate） |
| [`typescript/`](typescript) | TypeScript（AssemblyScript）SDK `@vera20k/sdk`，带 `vera20k` 构建命令和项目模板（[README](typescript/README.md)） |
| [`csharp/`](csharp) | C# SDK、NetWasm 构建集成和 `dotnet new` Mod 模板（[README](csharp/README.md)） |
| [`examples/rust/`](examples/rust) | Rust 示例模块 |
| [`examples/typescript/`](examples/typescript) | 这些示例的 TypeScript 版本 |
| [`examples/csharp/`](examples/csharp) | C# 示例，每个示例同时构建 `rules.wasm` 和 `ui.wasm` |

## 示例

大多数示例 Rust 和 TypeScript 两版都有，行为相同。除非注明，每个示例都是一个 `rules.wasm`。 C# 示例均包含两种模块的项目。

| 中文名 | 简介 | 源码目录 |
| --- | --- | --- |
| 最小模块 | 每 15 帧给所属方 0 加 100 块钱并记一行日志，第 30 帧设置红警 2 局部变量 5；引擎测试会运行它 | [Rust](examples/rust/minimal-rules) · [TypeScript](examples/typescript/minimal-rules) · [C#](examples/csharp/minimal-rules) |
| 击杀赏金（教程） | 模组教程里写的模块：谁击杀美国大兵或动员兵，谁得 200 块钱 | [Rust](examples/rust/tutorial-bounty) · [TypeScript](examples/typescript/tutorial-bounty) · [C#](examples/csharp/tutorial-bounty) |
| 动作演示 | 开局击杀地图上第一个步兵，用 `Super` 弹头打伤第一辆载具再修好、命令它警戒，并用原版动作 `SetGlobal` 设置全局变量 3 | [Rust](examples/rust/actions-demo) · [TypeScript](examples/typescript/actions-demo) · [C#](examples/csharp/actions-demo) |
| 修正值与变量 | 让第一个物体火力翻倍 30 帧，用物体变量标记它，把声明的全局变量 `Wave` 从 7 改成 8，修正值到期时记日志 | [Rust](examples/rust/modifier-vars) · [TypeScript](examples/typescript/modifier-vars) · [C#](examples/csharp/modifier-vars) |
| 规则与命令 | 在 `on_rules` 里把美国大兵（`E1`）的 `Strength` 翻倍，并给电脑所属方的一辆载具下命令 | [Rust](examples/rust/orders-rules) · [TypeScript](examples/typescript/orders-rules) · [C#](examples/csharp/orders-rules) |
| 受击触发器 | 运行时建一个重复的 `TakeDamage` 触发器，绑定地图上所有物体；每次受击在模块阶段运行 `OnHit`，设置局部变量 7 并记下伤害 | [Rust](examples/rust/panic-triggers) · [TypeScript](examples/typescript/panic-triggers) · [C#](examples/csharp/panic-triggers) |
| 伤害减半 | 用 `TakeDamage` 决策触发器绑定所有物体，每次受击在伤害写入前同步询问模块，物体只受一半伤害 | [Rust](examples/rust/decide-damage) · [TypeScript](examples/typescript/decide-damage) · [C#](examples/csharp/decide-damage) |
| 开火决策 | 通过决策的结果区作答：美国大兵每次开火射出两发子弹；美国大兵阵亡时不播单位损失语音，并总是抛出碎片 | [TypeScript](examples/typescript/decide-fire) · [C#](examples/csharp/decide-fire) |
| 试玩模块 | 开局在消息栏说明自己做什么；每 30 秒给每个人类玩家 1000 块钱；人类玩家的美国大兵、动员兵、灰熊和犀牛只受一半伤害 | [Rust](examples/rust/playtest) · [TypeScript](examples/typescript/playtest) · [C#](examples/csharp/playtest) |
| 老兵之怒 | 一局遭遇战里组合多种功能：击杀赏金、第三次击杀晋升老兵、残血坦克短暂强化、电脑对手每分钟在基地旁得到几辆坦克 | [Rust](examples/rust/veteran-fury) · [TypeScript](examples/typescript/veteran-fury) · [C#](examples/csharp/veteran-fury) |
| 攻城学说 | 围绕规则和决策：加载时基地防御血量翻倍，5 分钟前不能造重型坦克，10 分钟前不能排超级武器，前 3 分钟工程师不接受针对物体的命令，等等 | [Rust](examples/rust/siege-doctrine) · [TypeScript](examples/typescript/siege-doctrine) · [C#](examples/csharp/siege-doctrine) |
| 流星风暴 | 围绕地图本身：格子、计时器、随机数和原版触发动作，计时器触发器每 45 秒来一次 | [Rust](examples/rust/meteor-storm) · [TypeScript](examples/typescript/meteor-storm) · [C#](examples/csharp/meteor-storm) |
| 触发器实验室 | 给人类玩家逐个展示触发器系统，每个触发器在消息栏里报到 | [Rust](examples/rust/trigger-lab) · [TypeScript](examples/typescript/trigger-lab) · [C#](examples/csharp/trigger-lab) |
| 控制点基准 | 测试基准而不是玩法：尽量覆盖第一阶段的全部控制点，每个控制点第一次生效时记一行 `DEMO-OK`，引擎测试会运行它 | [Rust](examples/rust/control-bench) · [TypeScript](examples/typescript/control-bench) · [C#](examples/csharp/control-bench) |
| 军校 | 模块注册 INI 名字：modder 在 INI 里把可进驻建筑设成军校，步兵进驻后获得军衔，机制由模块实现 | [Rust](examples/rust/ini-academy) · [TypeScript](examples/typescript/ini-academy) · [C#](examples/csharp/ini-academy) |
| INI 光环 | 模块只提供积木，每个光环都由 modder 在 INI 里写，代码里没有写死的光环 | [Rust](examples/rust/ini-aura) · [TypeScript](examples/typescript/ini-aura) · [C#](examples/csharp/ini-aura) |
| INI 计数器 | 通用计数器，例如"拥有雷达时，每训练 10 个动员兵就送一辆犀牛坦克"，全部在 `rulesmd.ini` 里配置 | [Rust](examples/rust/ini-counter) · [TypeScript](examples/typescript/ini-counter) · [C#](examples/csharp/ini-counter) |
| 护盾 | modder 在 INI 里配置护盾，护盾机制由模块实现 | [Rust](examples/rust/ini-shield) · [TypeScript](examples/typescript/ini-shield) · [C#](examples/csharp/ini-shield) |
| 接管电脑玩家 | 接管所有电脑所属方，用一个很小的脚本 AI 来玩，全部通过命令，不凭空造单位 | [Rust](examples/rust/ai-takeover) · [TypeScript](examples/typescript/ai-takeover) · [C#](examples/csharp/ai-takeover) |
| 所属方生产控制 | `rules.wasm` + `ui.wasm`：客户端模块做的小侧边栏，开关所属方的生产控制（RFC 0001 0.3.0） | [Rust](examples/rust/house-control) · [C#](examples/csharp/house-control) |
| 购买援军 | `rules.wasm` + `ui.wasm`：客户端按钮发消息，模拟模块校验后在路径点 3 给发送者造一辆犀牛坦克并扣 2000 块钱 | [Rust](examples/rust/ui-reinforcements) · [TypeScript](examples/typescript/ui-reinforcements) · [C#](examples/csharp/ui-reinforcements) |
| 联机测试（Ping） | `rules.wasm` + `ui.wasm`：客户端模块开局后发一个 `Ping`，模拟模块给发送者 1 块钱并回 `Pong`；各机器对消息理解不一致就会不同步 | [Rust](examples/rust/ui-ping) · [TypeScript](examples/typescript/ui-ping) · [C#](examples/csharp/ui-ping) |
| 击杀星级 | `rules.wasm` + `ui.wasm`：每次击杀累加击杀数，每两次击杀升一级（最高 10 级）；客户端模块用状态模板在单位上画出等级和击杀数 | [TypeScript](examples/typescript/kill-stars) · [C#](examples/csharp/kill-stars) |
| 佣兵点兵场 | `rules.wasm` + `ui.wasm`：对一个电脑所属方的小型自走棋战役，用普通命令或客户端面板来玩 | [Rust](examples/rust/muster-field) · [TypeScript](examples/typescript/muster-field) · [C#](examples/csharp/muster-field) |
| AutoPlay 电脑 AI（Bot） | `Bots/*.wasm`（`vera:sim@1.0`）：跨阵营净室遭遇战电脑 AI，使用 `Rules::get` 动态规则识别、`budget_left()` 预算控制、`OrderRefused` 恢复与 `AttachRoutine` 微操（RFC 0.6.3–0.6.5） | [Rust](examples/rust/autoplay-bot) |
| AutoPlay 副驾驶（Co-pilot） | `Copilots/*.wasm`（`vera:client@1.0`）：运行在独立玩家客户端槽位中的净室副驾驶模块，提供可折叠的游戏内设置面板、持久化偏好设置、`client::rules_get` 规则读取，并尊重玩家编队与手动命令（RFC 0.6.3–0.6.7） | [Rust](examples/rust/autoplay-copilot) |

## Rust

从 <https://rustup.rs> 安装 Rust，加上 WebAssembly 目标，然后构建一个示例：

```sh
rustup target add wasm32-unknown-unknown
cd examples/rust/minimal-rules
cargo build --release
```

产物是 `target/wasm32-unknown-unknown/release/minimal_rules.wasm`，改名为 `rules.wasm`（客户端模块改名为 `ui.wasm`）。每个示例的 `.cargo/config.toml` 都按 `wasm32-unknown-unknown` 构建，只开引擎接受的 Wasm 特性；自己的 crate 照抄一份即可。这个 crate 还没发布到 crates.io，按路径依赖：

```toml
[dependencies]
vera20k-sdk = { path = "<本仓库路径>/rust/vera20k-sdk" }
```

## TypeScript

SDK 用 AssemblyScript 0.28.20 把 TypeScript 预先编译成 Wasm，游戏里不会出现 TypeScript。需要 Node.js。这个包还没发布到 npm，从本仓库的克隆里用：

```sh
cd typescript && npm install && cd ..
node typescript/bin/vera20k.js init my-module   # 客户端模块：init my-ui --ui
cd my-module
npm install
npm run build                                   # 生成 build/rules.wasm
```

项目里的 `vera.json` 写明模块的种类、入口、变量、通知和运行时，见 [typescript/README.md](typescript/README.md)。

## C#

安装 .NET SDK 10 或更新版本及 .NET 10 运行时，然后构建示例。

```sh
dotnet build examples/csharp/minimal-rules/Mod.slnx -c Release
dotnet build examples/csharp/ui-ping/Mod.slnx -c Release
```

每个解决方案都在示例目录下生成 `build/rules.wasm` 和 `build/ui.wasm`。NetWasm.Sdk 版本统一在 `global.json` 中固定。新 Mod 可使用 `Vera20k.Templates` NuGet 包提供的 `vera-mod` .NET 模板，通过继承 `RulesModule` / `ClientModule` 实现生命周期。环境和模板命令见 [C# SDK README](csharp/README.md)。

## 使用模块

| 模块 | 放进 Mod | 放进地图 | 独立目录 |
| --- | --- | --- | --- |
| `rules.wasm` | `Mods/<Mod>/rules.wasm`，和 mod 的 `mod.ini` 放在一起 | 写进地图文件，用游戏自带的 `asset wasm-embed` 工具 | `Bots/<名称>.wasm`（遭遇战电脑 AI） |
| `ui.wasm` | `Mods/<Mod>/ui.wasm` | 还没有工具能写入 | `Copilots/<名称>.wasm`（玩家副驾驶：选项 → 扩展 → 副驾驶） |

打包、INI 触发、限制和调试见[指南](https://github.com/YuriPlanet/vera20k/blob/main/docs/zh-CN/wasm-modules/guide.md)。

## 测试

```sh
cd typescript && npm install && npm test
```

`npm test` 构建所有 TypeScript 示例，用 `tsc` 做类型检查，并按引擎的加载规则（不需要引擎就能查的部分）检查每个模块。vera20k 自己的测试会运行构建好的模块，命令见 [typescript/README.md](typescript/README.md#tests)。

## 文档

文档在 vera20k 仓库里。写文档时 SDK 还在 vera20k 的 `sdk/` 目录下，所以文档里的 `sdk/rust/` 和 `sdk/typescript/` 就是本仓库的 `rust/` 和 `typescript/`。

| 文档 | 中文 | English |
| --- | --- | --- |
| 指南：功能、打包、限制 | [指南](https://github.com/YuriPlanet/vera20k/blob/main/docs/zh-CN/wasm-modules/guide.md) | [guide](https://github.com/YuriPlanet/vera20k/blob/main/docs/en/wasm-modules/guide.md) |
| Rust 教程（`rules.wasm`） | [Rust 教程](https://github.com/YuriPlanet/vera20k/blob/main/docs/zh-CN/wasm-modules/rust-tutorial.md) | [rust-tutorial](https://github.com/YuriPlanet/vera20k/blob/main/docs/en/wasm-modules/rust-tutorial.md) |
| Rust 客户端模块教程（`ui.wasm`） | [Rust 客户端教程](https://github.com/YuriPlanet/vera20k/blob/main/docs/zh-CN/wasm-modules/rust-ui-tutorial.md) | [rust-ui-tutorial](https://github.com/YuriPlanet/vera20k/blob/main/docs/en/wasm-modules/rust-ui-tutorial.md) |
| Rust SDK 参考 | [Rust SDK 参考](https://github.com/YuriPlanet/vera20k/blob/main/docs/zh-CN/wasm-modules/rust-sdk.md) | [rust-sdk](https://github.com/YuriPlanet/vera20k/blob/main/docs/en/wasm-modules/rust-sdk.md) |
| TypeScript 教程（`rules.wasm`） | [TypeScript 教程](https://github.com/YuriPlanet/vera20k/blob/main/docs/zh-CN/wasm-modules/ts-tutorial.md) | [ts-tutorial](https://github.com/YuriPlanet/vera20k/blob/main/docs/en/wasm-modules/ts-tutorial.md) |
| TypeScript 客户端模块教程（`ui.wasm`） | [TypeScript 客户端教程](https://github.com/YuriPlanet/vera20k/blob/main/docs/zh-CN/wasm-modules/ts-ui-tutorial.md) | [ts-ui-tutorial](https://github.com/YuriPlanet/vera20k/blob/main/docs/en/wasm-modules/ts-ui-tutorial.md) |
| TypeScript SDK 参考 | [TypeScript SDK 参考](https://github.com/YuriPlanet/vera20k/blob/main/docs/zh-CN/wasm-modules/ts-sdk.md) | [ts-sdk](https://github.com/YuriPlanet/vera20k/blob/main/docs/en/wasm-modules/ts-sdk.md) |
| RFC 0001 及接口附录 | [RFC](https://github.com/YuriPlanet/vera20k/blob/main/docs/zh-CN/rfcs/0001-wasm-extension-modules.md)、[附录](https://github.com/YuriPlanet/vera20k/blob/main/docs/zh-CN/rfcs/0001-wasm-extension-modules-api.md) | [RFC](https://github.com/YuriPlanet/vera20k/blob/main/docs/en/rfcs/0001-wasm-extension-modules.md), [appendix](https://github.com/YuriPlanet/vera20k/blob/main/docs/en/rfcs/0001-wasm-extension-modules-api.md) |
| 开发进度 | [开发进度](https://github.com/YuriPlanet/vera20k/blob/main/docs/zh-CN/wasm-modules/status.md) | [status](https://github.com/YuriPlanet/vera20k/blob/main/docs/en/wasm-modules/status.md) |

## 许可证

[MIT](LICENSE)
