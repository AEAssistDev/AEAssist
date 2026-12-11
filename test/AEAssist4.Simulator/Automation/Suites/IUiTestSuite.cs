namespace AEAssist4.Simulator.Automation.Suites;

// 单条 UI 自动化测试套件契约：在确定性的 UiTestSession 中编排交互步骤与针对性截图断言。
internal interface IUiTestSuite
{
    string Key { get; }
    string Title { get; }
    void Run(UiTestSession session);
}
