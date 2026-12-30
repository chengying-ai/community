[承影社区](https://github.com/chengying-ai/community) / [项目广场](https://github.com/chengying-ai/community/tree/main/公开项目) / 承影外脑搭建指南

# 承影外脑搭建指南

**把散落的笔记、文件和对话整理成一个能查原文、记住更正、换工具后还能重建的个人知识库。**

比如，你问 AI“观星夜为什么改到操场，以后都这样吗？”它搜到了两句话。

> 助手建议，以后每次也都在操场办，省得搬器材。
>
> 本人更正，这次屋顶检修，只改这一次，下回场地还没定。

哪句话算数？如果你回到更正传来之前，还能用今天的答案吗？这套指南带你把这些差别留在资料里，再亲手试一次。

**[先做一道不用安装的练习](chengying-brain-builder/手册/第一次试用.md)**　·　[下载指南和 Skill 0.1.0](https://github.com/chengying-ai/community/releases/tag/外脑搭建指南-v0.1.0)　·　[看我们重建时遇到的问题](chengying-brain-builder/手册/建设复盘.md)

## 选一种用法

| 你想怎么开始 | 先做这一步 | 最后拿到什么 |
| --- | --- | --- |
| 自己照着搭 | 打开[搭建流程](chengying-brain-builder/手册/从盘点到启用.md)，复制[工作表](chengying-brain-builder/模板/建库工作表.md) | 一批有原件、有出处、能追溯变化的资料 |
| 让 AI 带着搭 | 安装下方的 [Skill](chengying-brain-builder/SKILL.md)，或让能读文件的助手按手册走 | 按你的设备和资料范围分步搭建，留下验收结果 |
| 先在本机跑一遍 | 用 Python 3.10+ 跑[观星夜示例](chengying-brain-builder/手册/第一次试用.md) | 一份可打开、查询和还原的虚构文字库 |
| 已有旧知识库 | 先检查[多来源接入](chengying-brain-builder/手册/多来源接入.md)，再做[验收与恢复](chengying-brain-builder/手册/验收与恢复.md) | 一份依赖清单、旧题对照、切换和回退记录 |

手册和工作表可直接阅读。[本地小工具](chengying-brain-builder/工具/外脑.py)使用 Python 标准库，无需 API 密钥，运行时不联网。使用 AI 时，费用和资料处理方式取决于你选择的工具。

## 按顺序搭起来

1. **先留一道旧题。** 写下你想查回的一件事、原答案和依据，再留一件没有参与整理的事做测试。
2. **盘点与保全。** 找到实际原件和目录外引用。保留旧库，在独立的新目录处理。
3. **小批接入。** 保留正文和来源，把人说的话、AI 的建议、附件和重复导出分清楚。
4. **写下现行判断。** 标注什么时候发生、哪天才知道、谁确认、适用于哪里。后来的纠正另存，保留旧依据。
5. **查回并追问。** 从命中行读到前后文和原件。试着问发生了什么、本人做了什么、为何这样选、今天如何判断、该怎么回。
6. **恢复后再启用。** 换个目录还原，再查旧题、新题和不该出现的内容。切换前补上最后的增量，给旧入口留好回退方式。

## 在 Codex 里使用

从[发布页](https://github.com/chengying-ai/community/releases/tag/外脑搭建指南-v0.1.0)下载带版本号的指南压缩包并解压。新建一个练习工作区，把完整的 `chengying-brain-builder` 文件夹复制到该工作区的 `.agents/skills/` 下。检查路径为 `.agents/skills/chengying-brain-builder/SKILL.md`。在 Codex 打开这个工作区，新建会话，输入下面这段话。

```text
请用 $chengying-brain-builder 带我做一次虚构的观星夜练习。
不要读我的个人文件。先让我试答，再演示如何从原文查证、
区分当时和现在的结论，最后在新目录还原并查回同一道题。
```

准备接入自己的资料时，指定一个位于工具目录和公开仓库之外的私人目录。可以这样开始。

```text
请用 $chengying-brain-builder 帮我规划第一批个人外脑。
我想查清一个项目中途为什么换过方案。现在只有两版笔记和一封确认邮件。
先列出要保留的原件、时间、作者和验收问题，等我指定资料位置再读取。
```

只想看方法时直接读手册即可。技能目录和 `SKILL.md`、`agents/openai.yaml` 使用工具识别所需的名称，中文手册和小工具都放在技能目录内，便于单独复制。

## 公开范围与限制

本项目公开搭建方法、工作表、技能、示范程序和从零编写的虚构练习。个人资料由使用者在自己的环境中准备和保存。请用自拟例子[反馈问题](https://github.com/chengying-ai/community/issues/new/choose)。

首版工具面向小批量 UTF-8 纯文本和 Markdown，可登记原件、按获知日期查短语、隔离日常查询、核对文件并在新目录还原。会话导出、转写、语义检索、大规模迁移和换机验证在手册中给出操作办法，需要另备相应材料和工具。没有自动登录、同步、代发或后台任务。

## 方法参考

[LLM Knowledge Base](https://github.com/hey-dmitri/llm-knowledgebase) 展示了怎样把原始材料和持续维护的知识页分开。[Timelinize](https://timelinize.com/docs/importing-data) 可参考按来源导入与保留原件的做法。[LongMemEval](https://github.com/xiaowu0162/LongMemEval) 提供跨会话、时间变化和证据不足等测试思路。本项目可独立使用，无需安装这些项目。

## 许可

本项目目录内的原创手册、模板、示例、技能与代码统一采用 [MIT + NO CLAUDE（MITNC-1.0）](LICENSE)。**源码公开，附使用限制。** 许可排除 Anthropic 及第 2 条列明的相关方，其他使用者可依条款使用、修改、分发和商用。再分发时须保留规定声明及排除条款。独立用户为自身用途选择工具的边界见第 2(c) 条。

[许可原版](https://github.com/the-shop/mitnc/blob/v1.1/versions/MITNC-1.0/LICENSE) · [承影社区](https://github.com/chengying-ai/community)
