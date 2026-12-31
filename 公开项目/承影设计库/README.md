[承影社区](https://github.com/chengying-ai/community) / [项目广场](https://github.com/chengying-ai/community/tree/main/公开项目)

# 承影设计库

想为按钮加上悬停反馈、找一枚会动的收藏图标，或给视频选个转场？在承影设计库里搜「按钮」「爱心」或「转场」，就能对照不同项目的做法，收藏喜欢的效果，打开详情查看源码、版本和许可。

**[下载 1.4.0 · Windows x64](https://github.com/chengying-ai/community/releases/tag/承影设计库-v1.4.0)**　·　[首次同步与源码构建](./使用说明.md)　·　[查看全部 18 个来源](#来源与致谢)

承影设计库汇集了 **18 个 GitHub 仓库** 的开源数据和部分有使用限制的公开资料，涵盖界面组件、交互动效、图标、着色器和视频模板。首次联网同步后，即可离线搜索、预览和查阅源码。

下载 Windows 包后完整解压，准备好 Python、Git 和 Node.js，双击 **首次使用.cmd**。建库完成后，日常直接打开 **承影设计库.exe**。

## 在同一个画廊里比较效果

在「组件」里试用按钮和卡片，切到「应用」查找工作台和数据面板，或去「创意」研究品牌站的布局。按来源和许可筛选，点开详情对比不同实现。下图展示了在 Paper Shaders 中筛选「可播放」后得到的八种动态背景。

桌面版采用**轻量化 Rust 架构**。Rust 负责内容去重、建立索引和检索，SQLite 把索引保存在本机，窗口使用 Windows 的 WebView2 显示界面。

![素材画廊，可按类型、来源和许可筛选素材](./截图/素材画廊.png)

## 直接打开原仓库

点右上角的「18 个来源」，每行都列出项目名和 GitHub 链接。想了解某个组件怎么用，可以直接打开原仓库，看作者的示例和最新说明。

![收录来源，点击一行即可打开对应的 GitHub 仓库](./截图/收录来源.png)

## 随时检查更新，也能回到旧版

点搜索图标左侧的「更新管理」，查看最近更新时间、新增素材数和各仓库状态。点「立即更新」可实时检查上游最新提交，只拉取有变化的内容。需要找回之前的实现时，可以选择保留在本机的历史快照回滚。

默认每天检查一次。程序启动时和运行期间会判断是否到期，关闭期间错过的检查会在下次打开时补做。

![更新管理，查看各仓库状态、立即更新或选择快照回滚](./截图/更新管理.png)

画廊截自公开版，来源和更新窗口截自本机桌面版。**公开包不附带上游仓库或预编译的第三方素材。** 1.4.0 发布验证时，从空目录同步得到 12,690 项素材、17,341 个实现。7,305 项可直接预览，其余可查看源码和许可。实际数量随上游版本变化。

## 来源与致谢

感谢以下项目的作者、维护者和每一位贡献者。你们公开的代码、示例和设计经验，让我们可以把这些实现放在一起学习和比较。点击仓库名即可访问原项目。

| 项目 | GitHub 仓库 | 收录内容举例 |
| --- | --- | --- |
| DawnUI | [csuyincs-creator/dawnui](https://github.com/csuyincs-creator/dawnui) | 表单、工作台、数据面板 |
| shadcn/ui | [shadcn-ui/ui](https://github.com/shadcn-ui/ui) | 选择器、图表、侧边栏及其实现变体 |
| Uiverse Galaxy | [uiverse-io/galaxy](https://github.com/uiverse-io/galaxy) | 社区投稿的 CSS 按钮、开关、加载动画 |
| HyperUI | [markmead/hyperui](https://github.com/markmead/hyperui) | Tailwind CSS 营销页、电商和应用布局 |
| Coss UI | [cosscom/ui](https://github.com/cosscom/ui) | Coss UI、Origin UI 组件和 Cal.com 预约界面 |
| Kokonut UI | [kokonut-labs/kokonutui](https://github.com/kokonut-labs/kokonutui) | AI 对话、输入框和建议卡片 |
| React Bits | [DavidHDev/react-bits](https://github.com/DavidHDev/react-bits) | 文字动效、微交互和 WebGL 背景 |
| Magic UI | [magicuidesign/magicui](https://github.com/magicuidesign/magicui) | 渐变文字、光束、卡片网格 |
| Motion Primitives | [ibelick/motion-primitives](https://github.com/ibelick/motion-primitives) | 光标跟随、文字变形、倾斜效果 |
| Animate UI | [imskyleen/animate-ui](https://github.com/imskyleen/animate-ui) | 动态图标、复选框、滚动进度 |
| Paper Shaders | [paper-design/shaders](https://github.com/paper-design/shaders) | 水波、噪点、网格渐变着色器 |
| Lucide Animated | [pqoqubbw/icons](https://github.com/pqoqubbw/icons) | 带悬停动效的 React 图标 |
| Lucide | [lucide-icons/lucide](https://github.com/lucide-icons/lucide) | SVG 线性图标 |
| HyperFrames | [heygen-com/hyperframes](https://github.com/heygen-com/hyperframes) | 视频标题、字幕条、转场和画面叠加效果 |
| Remocn | [Remocn/remocn](https://github.com/Remocn/remocn) | Remotion 数字动效、图标和产品演示场景 |
| Snapcn | [shadcn-labs/snapcn](https://github.com/shadcn-labs/snapcn) | AI 对话、终端演示和设备边框 |
| Onda | [degueba/onda](https://github.com/degueba/onda) | 入场动画、图片揭示和数字滚动 |
| RemotionUI | [riaz37/remotion-ui](https://github.com/riaz37/remotion-ui) | 动态图表、时间线、卡片和视频场景 |

## 许可与使用范围

[MIT 许可](./LICENSE)仅适用于承影设计库的自研代码。承影名称和标志、第三方素材及依赖保留各自权利。各来源的代码、设计、媒体和依赖仍归相应权利人所有，使用时请查看素材详情里的作者、具体版本和许可原文。

本次收录版本中，DawnUI 仅限符合条款的非商业用途。React Bits 和 Animate UI 对组件单独或打包再分发有额外限制。使用视频组件时，还需分别核对 Remotion 等依赖的条款。

[逐库许可和版本记录](./项目文档/授权核验.md)　·　[软件依赖声明](./软件依赖声明.txt)　·　[返回项目广场](https://github.com/chengying-ai/community/tree/main/公开项目)　·　[反馈问题或建议](https://github.com/chengying-ai/community/issues/new/choose)
