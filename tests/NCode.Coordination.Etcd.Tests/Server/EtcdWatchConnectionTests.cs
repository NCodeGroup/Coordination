// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Text;

namespace NCode.Coordination.Etcd.Server.Tests;

public sealed class EtcdWatchConnectionTests
{
    private static EtcdWatchConnection Open(string body, int maxResponseBytes = 1_024)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var stream = new MemoryStream(bytes);
        var response = new HttpResponseMessage(HttpStatusCode.OK);

        return new EtcdWatchConnection(response, stream, 1, maxResponseBytes);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullResponse_Throws()
    {
        using var stream = new MemoryStream();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdWatchConnection(null!, stream, 0, 16)
        );

        Assert.Equal("response", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullBody_Throws()
    {
        using var response = new HttpResponseMessage(HttpStatusCode.OK);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdWatchConnection(response, null!, 0, 16)
        );

        Assert.Equal("body", exception.ParamName);
    }

    #endregion

    #region Endpoint Property Tests

    [Fact]
    public void Endpoint_Always_IsTheIndexItWasOpenedOn()
    {
        using var connection = Open("");

        Assert.Equal(1, connection.Endpoint);
    }

    #endregion

    #region ReadAsync Tests

    [Fact]
    public async Task ReadAsync_ResultsAfterAnEmptyLine_ReadsEachResult()
    {
        const string body =
            "{\"result\":{\"header\":{\"revision\":\"4\"},\"created\":true}}\n"
            + "\n"
            + "{\"result\":{\"header\":{\"revision\":\"5\"},\"events\":[{\"kv\":{\"key\":\"YQ==\",\"mod_revision\":\"5\"}}]}}\n";
        using var connection = Open(body);
        var cancellationToken = TestContext.Current.CancellationToken;

        var created = await connection.ReadAsync(cancellationToken);
        var changed = await connection.ReadAsync(cancellationToken);

        Assert.True(created.Created);
        var change = Assert.Single(changed.Events);
        Assert.Equal(5L, change.Kv?.ModRevision);
    }

    [Fact]
    public async Task ReadAsync_AnEndedStream_ThrowsUnavailable()
    {
        using var connection = Open("{\"result\":{\"created\":true}}");

        var exception = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await connection.ReadAsync(TestContext.Current.CancellationToken)
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(EtcdWatchConnection.EndedMessage, exception.Message);
    }

    [Fact]
    public async Task ReadAsync_AnErrorLine_ThrowsUnavailable()
    {
        using var connection = Open("{\"error\":{\"code\":14,\"message\":\"no leader\"}}\n");

        var exception = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await connection.ReadAsync(TestContext.Current.CancellationToken)
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.Equal(EtcdWatchConnection.ErrorMessage, exception.Message);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("not json")]
    public async Task ReadAsync_ALineThatIsNoResult_ThrowsUnavailable(string line)
    {
        using var connection = Open(line + "\n");

        var exception = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await connection.ReadAsync(TestContext.Current.CancellationToken)
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    [Fact]
    public async Task ReadAsync_ALineOverTheLimit_ThrowsLimitExceeded()
    {
        var line = "{\"result\":{\"cancel_reason\":\"" + new string('a', 64) + "\"}}\n";
        using var connection = Open(line, 32);

        var exception = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await connection.ReadAsync(TestContext.Current.CancellationToken)
        );

        Assert.Equal(CoordinationErrorCodes.LimitExceeded, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    [Fact]
    public async Task ReadAsync_ABrokenStream_ThrowsUnavailable()
    {
        using var response = new HttpResponseMessage(HttpStatusCode.OK);
        var stream = new BrokenStream();
        using var connection = new EtcdWatchConnection(response, stream, 0, 1_024);

        var exception = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await connection.ReadAsync(TestContext.Current.CancellationToken)
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.IsType<IOException>(exception.InnerException);
    }

    #endregion

    /// <summary>
    /// A stream whose every read fails, as a dropped connection's does.
    /// </summary>
    private sealed class BrokenStream : MemoryStream
    {
        public override ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default
        )
        {
            var dropped = new IOException("The connection dropped.");
            return ValueTask.FromException<int>(dropped);
        }
    }
}
