# 测试报告(2026-12-09,Linux x64 / .NET 10.0.115,非 Windows)

| 套件 | 命令 | 结果 |
|---|---|---|
| .NET(xUnit) | `dotnet test tests/StudiaAI.Tests -c Release` | **81 通过 / 0 失败** |
| 浏览器扩展提取器(jsdom) | `npm test`(browser-extension) | **5 通过 / 0 失败** |
| 全解决方案构建 | `dotnet build StudiaAI.sln -c Release` | 0 错误 0 警告 |
| win-x64 自包含交叉发布 | `dotnet publish src/StudiaAI.Desktop -r win-x64 --self-contained` | 成功(**未在 Windows 运行**) |

覆盖:指纹/规范化/去重/防抖/取消;答案解析;密钥库(往返、错口令、篡改、无明文);
Provider(流式、非流式、usage 不伪造、401/404/422/429 重试/5xx 重试/超时/断网/取消/空响应/格式不兼容/错误信息不泄密);
SQLite(迁移幂等、重启保留、中文空格路径、NULL usage、库文件无明文密钥、导出/删除、损坏库报错);
AnalysisService(去重只请求一次、并发 8 次同题只请求一次、失败可重试、取消);
本地桥(Origin/令牌/大小/路径/限流校验、真实 HTTP 往返、拒绝请求不触发回调、仅回环监听);
OCR 与捕获(临时截图用完即删及异常也删、受保护全黑帧检测、PNG 魔数校验、受保护拒绝不绕过、题目结构化与置信度评估、低置信度人工核对标记、外部命令 OCR 适配器与临时文件清理)。

测试过程中发现并修复的缺陷:
1. 题号正则把题干开头的数字(如"2+2")当题号,导致不同题误判为同一指纹 → 已修并加回归测试。
2. 防抖器在延时结束瞬间被新触发取消时仍会执行 → 已修;对应测试原本时序脆弱,已加宽时间窗。

**未覆盖/未执行**:WPF ViewModel 测试(逻辑在代码后置中,未做 ViewModel 抽象,因此没有)、真实 Edge/Chrome 加载扩展、真实 OmniRoute、Windows 实机、DPI/多显示器、发布目录完整性的 Windows 校验。
