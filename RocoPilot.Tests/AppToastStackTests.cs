using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using RocoPilot.Contracts.Services;
using RocoPilot.Controls;
using RocoPilot.Services;

namespace RocoPilot.Tests;

[TestClass]
public sealed class AppToastStackTests
{
    [TestMethod]
    public void PushPlacesNewestToastAtTopAndShiftsOlderToastsDown()
    {
        var stack = new AppToastStack<string>(maxVisibleCount: 5);

        Assert.AreEqual(0, stack.Push("first").Count);
        Assert.AreEqual(0, stack.Push("second").Count);
        Assert.AreEqual(0, stack.Push("third").Count);

        CollectionAssert.AreEqual(
            new[] { "third", "second", "first" },
            stack.Items.ToArray(),
            "新通知应排在顶部（索引 0），旧通知顺延往下排。");
    }

    [TestMethod]
    public void PushEvictsOldestToastFromBottomWhenExceedingMaxVisibleCount()
    {
        var stack = new AppToastStack<string>(maxVisibleCount: 3);

        stack.Push("first");
        stack.Push("second");
        stack.Push("third");
        var evicted = stack.Push("fourth");

        CollectionAssert.AreEqual(
            new[] { "first" },
            evicted.ToArray(),
            "超过上限时应从底部淘汰最旧的通知。");
        CollectionAssert.AreEqual(
            new[] { "fourth", "third", "second" },
            stack.Items.ToArray(),
            "淘汰最旧通知后应保留最新的三条并按新到旧排列。");
    }

    [TestMethod]
    public void RemoveAndRemoveFirstPreserveRelativeOrderOfRemainingToasts()
    {
        var stack = new AppToastStack<string>(maxVisibleCount: 5);
        stack.Push("first");
        stack.Push("second");
        stack.Push("third");

        Assert.IsTrue(stack.Remove("first"), "最旧通知先到期时应能正常移除。");
        CollectionAssert.AreEqual(new[] { "third", "second" }, stack.Items.ToArray());

        var dismissed = stack.RemoveFirst(item => item == "third");
        Assert.AreEqual("third", dismissed);
        CollectionAssert.AreEqual(new[] { "second" }, stack.Items.ToArray());
    }

    [TestMethod]
    public void ClearReturnsAllItemsAndEmptiesStack()
    {
        var stack = new AppToastStack<string>(maxVisibleCount: 5);
        stack.Push("first");
        stack.Push("second");

        var cleared = stack.Clear();

        CollectionAssert.AreEqual(new[] { "second", "first" }, cleared.ToArray());
        Assert.AreEqual(0, stack.Items.Count);
    }

    [TestMethod]
    public void InAppToastServiceRaisesShowAndDismissEvents()
    {
        var service = new InAppToastService();
        InAppToastItem? received = null;
        var dismissedIds = new List<Guid>();
        service.ToastRequested += (_, item) => received = item;
        service.ToastDismissRequested += (_, id) => dismissedIds.Add(id);

        var id = service.Show(InfoBarSeverity.Success, "已是最新版本", "当前已是最新版本。");

        Assert.AreNotEqual(Guid.Empty, id);
        Assert.IsNotNull(received);
        Assert.AreEqual(id, received.Id);
        Assert.AreEqual(InfoBarSeverity.Success, received.Severity);
        Assert.AreEqual("已是最新版本", received.Title);
        Assert.AreEqual("当前已是最新版本。", received.Message);
        Assert.AreEqual(InAppToastService.DefaultDuration, received.Duration);

        service.Dismiss(Guid.Empty);
        Assert.AreEqual(0, dismissedIds.Count, "忽略空 ID 的关闭请求。");

        service.Dismiss(id);
        CollectionAssert.AreEqual(new[] { id }, dismissedIds);
    }
}
