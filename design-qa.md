# Clipboard++ 书本界面验收

验收对象为 Windows 原生客户端。将定稿和实机的「默认」记事本画面按相同比例并排比较，编辑区显示同一段示例文字。定稿尺寸为 1536 × 1024，实机窗口为 1120 × 747，另检查 980 × 660 的最小窗口。条目数和修改时间取自隔离测试库。

## 对照与修订

| 核对项 | 实机检查结果 |
| --- | --- |
| 侧栏 | 首轮卡片过于紧凑，分组文字和笔记名称偏小。调整字号、行高、索引卡内边距和纸签间距后，两组目录的视觉分量接近定稿。 |
| 导航层级 | 「剪贴板」和「记事本」为栏目名。「历史」位于卡内作为可点击的父级；收藏、备注和分组向内缩进。横向分支连接到各行。 |
| 辅助符号 | 两个新增入口与文件夹下拉箭头使用同一浅灰褐色和图标字号。命中区大于符号本身。 |
| 材质与纸页 | 实机使用布纹、装订书脊、纸纹、纸签和层叠页边。当前篇使用浅绿色底与赤陶色书签。纸页底部另显示实际编辑时间与字数。 |
| 标题栏与操作 | 首轮搜索框偏短，已加宽。重命名和删除收入「更多」，记录开关与容量信息可在设置中操作。 |
| 最小窗口 | 修正历史详情列的宽度后，四位数筛选计数能完整显示；切到图片网格时筛选栏位置稳定。 |

[定稿与实机](artifacts/book-edition/release/对照.png) · [记事本](artifacts/book-edition/release/记事本.png) · [最小窗口](artifacts/book-edition/release/最小窗口.png) · [设置](artifacts/book-edition/release/设置.png)

## 功能验证

- 本轮专项 15 项通过，覆盖侧栏切换、文件夹菜单、归档与还原、设置中暂停及恢复记录。[专项结果](artifacts/book-edition/release/book-ui-results.txt)
- 存储自检 60 项通过。[自检结果](artifacts/book-edition/release-self/self-test-results.txt)
- 完整界面回归 463 项通过，2 项失败。图片文件的原路径显示和悬停预览在更新前的同环境对照中也未通过。[本版](artifacts/book-edition/regression/ui-test-results.txt) · [旧版](artifacts/book-edition/before/ui-test-results.txt)

final result: passed
