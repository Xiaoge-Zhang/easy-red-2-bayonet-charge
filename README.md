# Bayonet Charge | 刺刀冲锋

**Public Beta 1 — v0.2.2**  
*English & Chinese Description | 中英文介绍*

[Download the mod | 下载模组](https://github.com/Xiaoge-Zhang/easy-red-2-bayonet-charge/releases/download/v0.2.2-beta.1/BayonetCharge-PublicBeta1-0.2.2-win-x64.zip) · [Watch the demo on YouTube | 观看演示视频](https://youtu.be/qvYhQAbnOR8)

<p align="center">
  <img src="docs/H10633.jpg" width="460" alt="A British infantryman wearing a gas mask advances through smoke with a fixed bayonet.">
  <br>
  <sub>Photo / 照片 · Lt E. G. Malindine, War Office · <a href="https://commons.wikimedia.org/wiki/File:The_British_Army_in_Britain,_1941_H10633.jpg">Imperial War Museums, H 10633</a> · 1941</sub>
</p>

---

## English

### 【Introduction】

**FIX BAYONETS! CHARGE!**

Inspired by Battlefield 1, this mod introduces a dedicated bayonet charge mechanic to Easy Red 2.

Fix your bayonet, let out a battle cry, and charge!

### 【Features】

- **Bayonet Charge** — Accelerate up to 135% of normal sprint speed, trading some maneuverability for speed.
- **Lethal Impact** — Instantly kill the first enemy soldier struck by your bayonet.
- **Finishing Animation** — Pull your bayonet out of the fallen enemy after a successful charge.
- **Faction-Specific Battle Cries** — Your soldier will shout in their native language when initiating a charge.
- **Weapon Animations** — Lower your weapon and point your bayonet forward while charging.
- **First- and Third-Person Support** — Experience the charge from either perspective.
- **Universal Compatibility** — Supports all factions and bayonet-compatible weapons, including rifles, submachine guns, shotguns, and light machine guns.
- **Customizable Gameplay** — Adjust the maximum charge duration and recovery time through the in-game settings.

### 【How to Charge】

1. Equip a weapon with a mounted or extended bayonet.
2. Start sprinting.
3. Briefly tap the melee attack key (**V** by default).
4. **CHARGE!**

Once initiated, the charge continues automatically, even if you release the sprint and movement keys.

You can still steer during the charge, although your turning speed is slightly reduced.

Press **S** to cancel the charge. Shooting, aiming, reloading, throwing grenades, bandaging, and opening your inventory will also interrupt it.

### 【Things to Know】

- A charge lasts up to **10 seconds** by default.
- After charging, your soldier becomes winded and cannot sprint for **2.5 seconds**.
- Both durations are independent of the game's stamina system.
- Getting wounded during a charge will not interrupt it. However, you must bandage yourself before initiating another charge.
- Running into an obstacle for too long will stop the charge.
- Friendly soldiers cannot be killed by the bayonet charge.
- The battle cry does not issue a charge command to your squad.

### 【Customization】

Navigate to **Settings → Gameplay → Bayonet Charge**.

| Setting | Default | Adjustable range |
|---|---:|---:|
| Maximum charge duration | 10 seconds | 1–30 seconds |
| Winded duration | 2.5 seconds | 0.5–10 seconds |

### 【Prerequisites & Downloads】

This mod requires **BepInEx 6 IL2CPP x64**.

If you have already installed my [Artillery Crew](https://github.com/Xiaoge-Zhang/easy-red-2-artillery-crew) or [Mission Checkpoints](https://github.com/Xiaoge-Zhang/easy-red-2-mission-checkpoints) mod and it is working correctly, you can skip this section. All three mods can be used together or independently.

1. Visit the [official BepInEx download page](https://builds.bepinex.dev/projects/bepinex_be).
2. Find the tested build **#794** and download `BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.794+54792c7.zip`.
3. Right-click Easy Red 2 in your Steam Library and select **Manage → Browse local files**.
4. Extract everything inside the archive into your Easy Red 2 installation directory, where `Easy Red 2.exe` is located.
5. Launch the game with an internet connection, wait until you reach the main menu, and then exit. The first launch may take several minutes.

### 【Installation】

1. [Download this mod's ZIP file](https://github.com/Xiaoge-Zhang/easy-red-2-bayonet-charge/releases/download/v0.2.2-beta.1/BayonetCharge-PublicBeta1-0.2.2-win-x64.zip).
2. Right-click Easy Red 2 in your Steam Library and select **Manage → Browse local files**.
3. Drag the `BepInEx` folder from the downloaded archive into your game directory and merge the folders.
4. Launch the game and enjoy!

The final installation path should be `Easy Red 2\BepInEx\plugins\ER2BayonetCharge.dll`.

To verify that the mod is installed correctly, open Settings → Gameplay and scroll to the bottom. You should see the two new Bayonet Charge sliders.

### 【Uninstallation】

Close the game and delete `ER2BayonetCharge.dll`. You can leave BepInEx and your other mods installed.

### 【AI Disclosure】

This mod was designed by the author, coded by AI (OpenAI Codex), and tested through actual gameplay. No AI service is required to play.

---

**Current Version**　Public Beta 1 (0.2.2)  
**Tested Game Version**　Easy Red 2 v2.1.2  
**Platform**　Steam | Windows 64-bit | Single Player

Good luck on the battlefield!

---

## 中文介绍

### 【模组介绍】

**上刺刀！冲锋！**

本模组受到《战地1》的启发，为《Easy Red 2》加入了独立的刺刀冲锋机制。

装上刺刀，发出战吼，冲锋！

### 【模组功能】

- **刺刀冲锋** —— 冲锋速度最高可达正常奔跑速度的135%，代价是略微降低转向速度。
- **一击毙命** —— 直接击杀刺刀命中的第一名敌方士兵。
- **处决动画** —— 成功命中敌人后，士兵会将刺刀从倒下的敌人身上拔出。
- **阵营专属战吼** —— 发起冲锋时，士兵会使用所属阵营的原版冲锋语音。
- **专属持枪姿势** —— 冲锋时，士兵会将枪身放平，刺刀指向前方。
- **支持第一及第三人称** —— 两种视角下均可使用刺刀冲锋。
- **全阵营及多种武器支持** —— 支持所有阵营及能够装备刺刀的武器，包括步枪、冲锋枪、霰弹枪和轻机枪。
- **自定义游戏体验** —— 玩家可以在游戏设置中自由调整冲锋持续时间及冲锋后的恢复时间。

### 【如何使用】

1. 装备一把已经安装或展开刺刀的武器。
2. 开始奔跑。
3. 轻按近战攻击键（默认为 **V**）。
4. **冲锋！！！**

冲锋一旦开始，即使松开奔跑键和前进键，士兵也会继续向前冲锋。

冲锋过程中仍然可以调整方向，但转向速度会略微降低。

按下 **S** 键可以主动终止冲锋。射击、瞄准、换弹、投掷手雷或烟雾弹、包扎以及打开背包等操作也会中断冲锋。

### 【机制说明】

- 默认情况下，冲锋最长可持续 **10秒**。
- 冲锋结束后，士兵将进入短暂的力竭状态，**2.5秒**内无法奔跑。
- 冲锋时间及力竭时间均独立于游戏原有的体力系统。
- 冲锋过程中负伤不会打断冲锋，但负伤的士兵必须完成包扎后才能再次发起冲锋。
- 长时间受到障碍物阻挡将自动终止冲锋。
- 刺刀冲锋不会击杀友军。
- 冲锋战吼仅为语音效果，不会向所属班组下达冲锋命令。

### 【自定义设置】

进入 **设置 → 游戏性（Gameplay）→ Bayonet Charge**，即可调整以下参数。

| 设置项目 | 默认值 | 可调范围 |
|---|---:|---:|
| 最大冲锋时间 | 10秒 | 1–30秒 |
| 冲锋后力竭时间 | 2.5秒 | 0.5–10秒 |

### 【前置模组及下载】

本模组需要 **BepInEx 6 IL2CPP x64**。

如果你已经安装了我的[火炮班组模组（Artillery Crew）](https://github.com/Xiaoge-Zhang/easy-red-2-artillery-crew)或[战役检查点模组（Mission Checkpoints）](https://github.com/Xiaoge-Zhang/easy-red-2-mission-checkpoints)，并且能够正常运行，可以直接跳过此步骤。三个模组可以同时使用，也可以独立使用。

1. 前往 [BepInEx 官方下载页面](https://builds.bepinex.dev/projects/bepinex_be)。
2. 找到经过测试的 **#794** 版本，下载 `BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.794+54792c7.zip`。
3. 在 Steam 游戏库中右键点击 Easy Red 2，选择 **管理 → 浏览本地文件**。
4. 将压缩包内的所有内容解压至游戏根目录，即 `Easy Red 2.exe` 所在的文件夹。
5. 联网启动一次游戏，等待进入主菜单后退出。首次启动可能需要几分钟。

### 【模组安装】

1. [下载本模组的压缩包](https://github.com/Xiaoge-Zhang/easy-red-2-bayonet-charge/releases/download/v0.2.2-beta.1/BayonetCharge-PublicBeta1-0.2.2-win-x64.zip)。
2. 在 Steam 游戏库中右键点击 Easy Red 2，选择 **管理 → 浏览本地文件**。
3. 将压缩包内的 `BepInEx` 文件夹拖入游戏根目录，合并同名文件夹。
4. 启动游戏，享受战斗！

安装完成后，文件路径应为 `Easy Red 2\BepInEx\plugins\ER2BayonetCharge.dll`。

如需确认模组是否安装成功，可以进入设置 → 游戏性，滑动至页面底部。如果能够看到新增的两个刺刀冲锋设置滑块，即代表模组已成功加载。

### 【卸载方法】

退出游戏，删除 `ER2BayonetCharge.dll` 即可，无需删除 BepInEx 或其他模组。

### 【AI 说明】

本模组的功能由作者设计，代码由 AI（OpenAI Codex）编写，并经过实际游戏测试。游玩时无需使用任何 AI 服务。

---

**当前版本**　Public Beta 1（0.2.2）  
**测试游戏版本**　Easy Red 2 v2.1.2  
**运行平台**　Steam | Windows 64位 | 单人游戏

祝各位战斗顺利！
