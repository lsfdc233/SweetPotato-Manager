// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

namespace SweetPotatoManager.Services;

internal static class StartupUpdates
{
    internal static bool ShouldOffer(bool background, string tag, string ignored) =>
        !background || !string.Equals(tag, ignored, StringComparison.Ordinal);

    // 两个任务并行，窗口关闭后才决定是否继续整合包检查。
    internal static async Task RunAsync(Task<string?> check, Task welcome,
        Func<string, Task<bool>> showUpdate, Func<Task> checkPack)
    {
        await welcome;
        var tag = await check;
        if (string.IsNullOrEmpty(tag) || !await showUpdate(tag))
            await checkPack();
    }
}
