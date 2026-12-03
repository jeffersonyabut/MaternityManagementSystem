using MaternityManagementSystem.Services;

namespace MaternityManagementSystem.Tests;

public sealed class SingleInstanceGuardTests
{
    [Fact]
    public void MutexIsExclusiveAndCanBeAcquiredAfterRelease()
    {
        string mutexName = $@"Local\Goldi.Tests.{Guid.NewGuid():N}";

        using (var first = new SingleInstanceGuard(mutexName))
        {
            Assert.True(first.IsFirstInstance);

            bool secondAcquired = true;
            var secondAttempt = new Thread(() =>
            {
                using var second = new SingleInstanceGuard(mutexName);
                secondAcquired = second.IsFirstInstance;
            });
            secondAttempt.Start();
            Assert.True(secondAttempt.Join(TimeSpan.FromSeconds(5)));
            Assert.False(secondAcquired);
        }

        using var afterRelease = new SingleInstanceGuard(mutexName);
        Assert.True(afterRelease.IsFirstInstance);
    }
}
