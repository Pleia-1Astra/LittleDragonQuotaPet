# GPT Q版60fps动作素材来源（v0.4.0）

参考项目：https://github.com/lXiaoSel1/AI-Buddy
官方动作包：https://github.com/lXiaoSel1/AI-Buddy/releases/download/v1.9.2/AI-Buddy-1.9.2-motion-chatgpt-60fps.zip

来源ZIP大小165,595,088字节，已核验官方发布页SHA-256：
`db52ee89f764766710b2abbd74b8864bf1f3a30a4a311e0b3ef294c1ceda66a7`

## 本版不再用静态姿态模拟动画

- 从官方60fps包的透明VP9视频解码，24段动作各310帧、60fps，共7,440帧；不复制帧凑数、不把30fps标成60fps。
- `assets/pet-characters/chatgpt/<动作>/motion.webm`：idle、wave、jump、move-left、move-right、working、waiting、reviewing、fail、look，以及8种emotion动作。
- `assets/interaction-samples/chatgpt/<动作>-approved-e1-20261020/motion.webm`：sleep-enter、sleep-loop、wake、throw-start、throw-loop、land-recover。
- 输出为 `art/motion60/<动作>.qpa`：独立实现的索引帧包，BGRA像素逐帧Deflate压缩，保留透明通道，不依赖用户电脑的视频解码器。
- 所有动作等比缩放到240×300统一透明画布，保留原576×624完整画布，不独立裁剪每帧；适合默认210px桌宠。放大到400px会比原始576px资源柔和。
- `art/motion60/manifest.json`列出全部原路径、60fps标记、帧数及每个转换文件SHA-256。
- 运行时按60Hz时间轴选帧，并利用WPF渲染事件同步刷新；慢机器可能跳过过期帧追上时间，不把动画整体拖慢。实际显示帧率仍受显示器、系统负载和WPF合成器限制。
- 异步读取、缓存最多3个压缩动作包，重复使用像素缓冲及WriteableBitmap；未将7,440帧全部解压常驻内存。
- 视线跟随仍按鼠标方向取look帧（源30至269，240个方向索引），不是强迫角色始终环视；PNG方向图集及静态PNG只作为缺失/首次加载的回退。
- 完整飞行/落稳素材可在右键「陪伴动作 → 更多60fps动作」展示，但没有新增把角色实际抛飞的物理系统。

## v0.4.4 头像图标

- 经用户确认，选用与 `pet.png` 相同的 Q 版正面微笑姿态，保留龙角并裁切头像。高清来源为上述官方 idle 视频透明解码原帧 `inputs/motion60/decode-alpha.png`（576×624），裁切矩形 `(144,148,424,428)`，保存为 `icon-source.png`。
- `python prepare-icon.py` 从该裁切图生成九尺寸透明 `pet.ico`、256px `pet-icon.png` 和深浅背景 `icon-preview.png`。图标嵌入 Windows EXE 及托盘/WPF 窗口共享资源；不修改动作帧，也不新增角色美术授权。

## 可复现导入

`python prepare-motion60.py <官方60fps ZIP> <ffmpeg路径>`，需Pillow与带libvpx-vp9的FFmpeg，仅素材制作时需要。FFmpeg显式使用libvpx-vp9解码alpha，输出RGBA/BGRA。普通源码构建及程序运行只需.NET Framework4.8，不附带、不安装Python或FFmpeg。

`pet.png`、`art/*.png`均从相应60fps包第0帧生成；gaze-atlas.png为look源30至268的120个回退方向。`prepare-art.py`是当前导入脚本的兼容入口。

## v0.4.7 使用气泡轮廓

用户提供 `DeepSeek-Balance-Whale-Widget-0.4.2.zip` 中 `assets/whale-widget.js` 的 `FRAME_CLASSIC_BIG_D` / `FRAME_CLASSIC_SMALL` 是代码绘制的矢量轮廓，不是独立气泡图片。`SpeechBubble.cs` 将该路径及两个椭圆坐标改编为WPF图形，重新缩放并使用薄荷绿/奶白/淡紫配色。来源：https://github.com/MeteorNOX/DeepSeek-Balance-Whale-Widget ，作者MeteorNOX，MIT代码许可原文随 `THIRD-PARTY-NOTICES.txt` 一起分发。

参考包的PROVENANCE明确将图片/GIF/音效等媒体排除在MIT范围外；本版没有复制、修改或重新分发这些媒体，仅改编代码中的气泡几何轮廓。小龙娘本体素材授权边界仍沿用本文其他说明。

## 行为参考与权利说明

以下JS仅用于理解方向约定，未复制到本程序：
- https://github.com/lXiaoSel1/AI-Buddy/blob/main/src/pet-actions.mjs
- https://github.com/lXiaoSel1/AI-Buddy/blob/main/src/frame-sequence.mjs
- https://github.com/lXiaoSel1/AI-Buddy/blob/main/test/gaze-calibrated-arc.test.mjs

原项目的第三方说明：https://github.com/lXiaoSel1/AI-Buddy/blob/main/THIRD_PARTY_NOTICES.md
原项目署名Copyright2026 lXiaoSel1，代码与文档为Apache-2.0附Commons Clause；这不代表角色美术统一授权。其说明指出新角色以参考设计生成，通用再分发许可尚未逐一核实。参考来源链包括ZipZipPipe图库（https://genderswapai.com/zh-CN/ai-gijinka/gallery），动作由MiniMax H3生成并使用RIFE补帧。

本版按用户指示制作本地桌宠。对外传播/商业使用前仍须向素材权利人确认许可；未给角色素材附加MIT或其他新增许可。

## 项目交接后的本地素材位置

历史工程、旧版发布包和下载缓存已按用户要求清理。唯一保留的开发目录为 `workspace/quota-pet-v7`；官方原始动作ZIP和透明idle原帧归入该目录的 `asset-sources/`，运行时使用已转换的 `art/`。来源ZIP和许可说明继续保留，不需要恢复旧工程即可构建。
