# 开源项目审查

审查日期:2026-12-09。方法:`gh api` 读取仓库根目录 LICENSE 文件首行、最近推送时间、Release 数、README 开头。**未克隆代码、未构建、未做功能验证。** "有仓库"≠"兼容已验证"。

> 候选名称来自任务书,但任务书未给出仓库 URL。下表是按名称检索后**最可能**的匹配,**所有权/同名项目需你确认**。

| 候选 | 匹配仓库 | LICENSE 文件首行 | 最近推送 | Release | 可借鉴 | 风险/结论 |
|---|---|---|---|---|---|---|
| Nemo Assistant | SevenBT/nemo-assistant | MIT License (LICENSE) | 2026-11-28 | 3 | 悬浮助手交互概念(Python) | 语言不同,仅借鉴概念 |
| ScreenAssistant | Satyam1616/ScreenAssistant | MIT License | 2026-09-30 | 1 | 热键→截屏→本地OCR→流式答案→置顶浮层流程(C#) | 与目标最接近;star 少、维护度低;使用前须读源码核实 |
| TextLayer | **未找到可信匹配** | — | — | — | — | 检索结果均为无关项目,需你提供 URL |
| The-Eye | **未找到可信匹配**(EgeBalci/The-Eye 是 GPL-3.0 的监控脚本,明显无关) | — | — | — | — | 不采用;需你提供 URL |
| Snapboard | Flowdesktech/Snapboard | MIT(LICENSE.md 首行 "# MIT License") | 2026-04-19 | 2 | Windows 截图/OCR 工具的捕获实现(C#) | 非 AI 项目;可参考捕获与 DPI 处理 |
| CyberSnap | CyberGems/CyberSnap | **GNU GPL v3** | 2026-12-09 | 30 | OCR/截图功能思路 | **GPL-3.0:不得并入非 GPL 发布的代码,仅借鉴概念** |
| XueXiTong-Ai-Assistant | YearEnd1/XueXiTong-Ai-Assistant | MIT | 2026-10-21 | 7 | 题目提取 DOM 思路 | README 自述"自动答题/回填/考试页面";**与 StudiaAI "不自动提交/不针对考试"原则冲突,不复用代码** |
| AI-Quiz-Assistant | **未找到可信匹配** | — | — | — | — | 需你提供 URL |
| Fk-Chaoxing-Extension | iPycc/Fk-Chaoxing-Extension | MIT | 2026-11-18 | 6 | — | 功能含"解除复制限制、字体解密、AI 自动答题":**属于绕过页面保护,不采用** |
| chaoxing-ai-assistant | zhu-hailin/chaoxing-ai-assistant | MIT | 2026-12-08 | 30 | — | README 含"防暂停视频、全自动刷课、一键完成作业":**与"不自动刷课/批量提交"冲突,不采用** |

## 结论
1. 许可证来自仓库 LICENSE 文件首行;未读取完整条款,**引入任何代码前须全文复核**。
2. 本项目**未复制任何上述仓库的代码**,StudiaAI 全部为独立实现。
3. GPL(CyberSnap)仅作概念参考。多个学习通项目含自动答题/刷课/解除限制功能,与规划书 §4.3 冲突,仅作为"需要避免的行为"参考。
4. 仍需用户确认的:TextLayer、The-Eye、AI-Quiz-Assistant 的准确仓库地址。
