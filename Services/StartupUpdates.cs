namespace SweetPotatoManager.Services;

internal static class StartupUpdates
{
    // 欢迎动画与管理器检查可以并行。等玩家决定后才允许访问整合包仓库。
    internal static async Task RunAsync(Task<string?> check, Task welcome,
        Func<string, Task<bool>> prompt, Action openManager, Func<Task> checkPack)
    {
        await welcome;
        var tag = await check;
        if (!string.IsNullOrEmpty(tag) && await prompt(tag))
            openManager();
        else
            await checkPack();
    }
}
