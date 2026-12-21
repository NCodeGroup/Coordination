// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Tests.Servers;

public sealed class EtcdTestScopeTests
{
    #region CreateConflicts Tests

    [Fact]
    public void CreateConflicts_Always_MakesOneAttempt()
    {
        var conflicts = EtcdTestScope.CreateConflicts();

        Assert.Equal(1, conflicts.MaxAttempts);
    }

    #endregion

    #region CreateKeys Tests

    [Fact]
    public void CreateKeys_Always_UsesTheKeyPrefix()
    {
        var keys = EtcdTestScope.CreateKeys();

        Assert.Equal(EtcdTestScope.KeyPrefix, keys.Prefix);
    }

    #endregion

    #region Dispose Tests

    [Fact]
    public void Dispose_WhenOneFails_DisposesTheOthers()
    {
        var fault = new InvalidOperationException("dispose");
        var failing = new Disposable(fault);
        var after = new Disposable(null);
        var scope = new EtcdTestScope();
        scope.Own(failing);
        scope.Own(after);

        Assert.Throws<InvalidOperationException>(scope.Dispose);

        Assert.True(after.Disposed);
    }

    [Fact]
    public void Dispose_WhenOneFails_RethrowsItsException()
    {
        var fault = new InvalidOperationException("dispose");
        var failing = new Disposable(fault);
        var scope = new EtcdTestScope();
        scope.Own(failing);

        var exception = Assert.Throws<InvalidOperationException>(scope.Dispose);

        Assert.Same(fault, exception);
    }

    [Fact]
    public void Dispose_WhenTwoFail_ThrowsBothInOrder()
    {
        var first = new InvalidOperationException("first");
        var second = new InvalidOperationException("second");
        var failingFirst = new Disposable(first);
        var failingSecond = new Disposable(second);
        var scope = new EtcdTestScope();
        scope.Own(failingFirst);
        scope.Own(failingSecond);

        var exception = Assert.Throws<AggregateException>(scope.Dispose);

        Assert.Equal<Exception>([first, second], exception.InnerExceptions);
    }

    [Fact]
    public void Dispose_AfterAFailure_DisposesNothingAgain()
    {
        var fault = new InvalidOperationException("dispose");
        var failing = new Disposable(fault);
        var scope = new EtcdTestScope();
        scope.Own(failing);
        Assert.Throws<InvalidOperationException>(scope.Dispose);

        var exception = Record.Exception(scope.Dispose);

        Assert.Null(exception);
    }

    #endregion

    private sealed class Disposable(Exception? fault) : IDisposable
    {
        public bool Disposed { get; private set; }

        public void Dispose()
        {
            Disposed = true;
            if (fault is not null)
            {
                throw fault;
            }
        }
    }
}
