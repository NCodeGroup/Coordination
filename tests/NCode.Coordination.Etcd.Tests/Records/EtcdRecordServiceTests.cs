// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Records.Tests;

public sealed class EtcdRecordServiceTests(EtcdServers servers) : IDisposable
{
    private EtcdServiceSetup<EtcdRecordService> Setup { get; } =
        new(servers, (server, leases, keys) => new EtcdRecordService(server, leases, keys));

    private Keyspace Keyspace => Setup.Keyspace;

    private EtcdKeys Keys => Setup.Keys;

    public void Dispose() => Setup.Dispose();

    #region CreateAsync Tests

    [Fact]
    public async Task CreateAsync_BoundToASessionTheProviderNeverIssued_ReturnsSessionEnded()
    {
        var (_, service) = Setup.CreateUnreached();
        var key = new CoordinationKey(Keyspace, "cfg");
        var session = new SessionId(Keyspace, "session-1");
        var lifetime = RecordLifetime.ForSession(session);

        var result = await service.CreateAsync(
            key,
            (byte[])[1],
            lifetime,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(RecordWriteStatus.SessionEnded, result.Status);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task CreateAsync_BoundToASessionWhoseLeaseIsGone_ReturnsSessionEndedAndWritesNothing(
        string release
    )
    {
        var (server, service) = Setup.Create(release);
        var cancellationToken = TestContext.Current.CancellationToken;
        var key = new CoordinationKey(Keyspace, "cfg");
        var session = new SessionId(Keyspace, "00000000000000ab");
        var marker = Keys.ForSession(Keyspace, session.Value);
        var put = new EtcdPutRequest { Key = marker, Value = [1] };
        await server.PutAsync(put, cancellationToken);
        var lifetime = RecordLifetime.ForSession(session);

        var result = await service.CreateAsync(key, (byte[])[1], lifetime, null, cancellationToken);

        Assert.Equal(RecordWriteStatus.SessionEnded, result.Status);
        var record = await service.ReadAsync(key, null, cancellationToken);
        Assert.Null(record);
    }

    #endregion

    #region CompareAndSwapAsync Tests

    [Fact]
    public async Task CompareAndSwapAsync_BoundToASessionTheProviderNeverIssued_ReturnsSessionEnded()
    {
        var (_, service) = Setup.CreateUnreached();
        var key = new CoordinationKey(Keyspace, "cfg");
        var session = new SessionId(Keyspace, "session-1");
        var lifetime = RecordLifetime.ForSession(session);
        var revision = new Revision(1);

        var result = await service.CompareAndSwapAsync(
            key,
            revision,
            (byte[])[1],
            lifetime,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(RecordWriteStatus.SessionEnded, result.Status);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task CompareAndSwapAsync_BoundToASessionWhoseLeaseIsGone_ReturnsSessionEnded(
        string release
    )
    {
        var (server, service) = Setup.Create(release);
        var cancellationToken = TestContext.Current.CancellationToken;
        var key = new CoordinationKey(Keyspace, "cfg");
        var created = await service.CreateAsync(
            key,
            (byte[])[1],
            RecordLifetime.Persistent,
            null,
            cancellationToken
        );
        var session = new SessionId(Keyspace, "00000000000000ab");
        var marker = Keys.ForSession(Keyspace, session.Value);
        var put = new EtcdPutRequest { Key = marker, Value = [1] };
        await server.PutAsync(put, cancellationToken);
        var lifetime = RecordLifetime.ForSession(session);
        var revision = Assert.IsType<Revision>(created.Revision);

        var result = await service.CompareAndSwapAsync(
            key,
            revision,
            (byte[])[2],
            lifetime,
            null,
            cancellationToken
        );

        Assert.Equal(RecordWriteStatus.SessionEnded, result.Status);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task CompareAndSwapAsync_BoundToASessionOnAnAbsentRecord_ReturnsNotFound(
        string release
    )
    {
        var (server, service) = Setup.Create(release);
        var cancellationToken = TestContext.Current.CancellationToken;
        var key = new CoordinationKey(Keyspace, "cfg");
        var session = new SessionId(Keyspace, "00000000000000ab");
        var marker = Keys.ForSession(Keyspace, session.Value);
        var put = new EtcdPutRequest { Key = marker, Value = [1] };
        await server.PutAsync(put, cancellationToken);
        var lifetime = RecordLifetime.ForSession(session);
        var revision = new Revision(1);

        var result = await service.CompareAndSwapAsync(
            key,
            revision,
            (byte[])[2],
            lifetime,
            null,
            cancellationToken
        );

        Assert.Equal(RecordWriteStatus.NotFound, result.Status);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task CompareAndSwapAsync_BoundToASessionOnAnotherRevision_ReturnsConflict(
        string release
    )
    {
        var (server, service) = Setup.Create(release);
        var cancellationToken = TestContext.Current.CancellationToken;
        var key = new CoordinationKey(Keyspace, "cfg");
        var created = await service.CreateAsync(
            key,
            (byte[])[1],
            RecordLifetime.Persistent,
            null,
            cancellationToken
        );
        var session = new SessionId(Keyspace, "00000000000000ab");
        var marker = Keys.ForSession(Keyspace, session.Value);
        var put = new EtcdPutRequest { Key = marker, Value = [1] };
        await server.PutAsync(put, cancellationToken);
        var lifetime = RecordLifetime.ForSession(session);
        var written = Assert.IsType<Revision>(created.Revision);
        var other = new Revision(written.Value + 1);

        var result = await service.CompareAndSwapAsync(
            key,
            other,
            (byte[])[2],
            lifetime,
            null,
            cancellationToken
        );

        Assert.Equal(RecordWriteStatus.Conflict, result.Status);
        var record = await service.ReadAsync(key, null, cancellationToken);
        Assert.NotNull(record);
        Assert.Equal(written, record.Revision);
    }

    #endregion

    #region ReadAsync Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task ReadAsync_AValueTheProviderDidNotWrite_IsUnavailableAndKnown(string release)
    {
        var (server, service) = Setup.Create(release);
        var key = new CoordinationKey(Keyspace, "cfg");
        var put = new EtcdPutRequest { Key = Keys.ForKey(key, EtcdKeys.Records), Value = [1] };
        await server.PutAsync(put, TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await service.ReadAsync(key, null, TestContext.Current.CancellationToken)
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    #endregion

    #region TakeAsync Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task TakeAsync_AValueTheProviderDidNotWrite_IsUnavailableAndUnknown(string release)
    {
        var (server, service) = Setup.Create(release);
        var key = new CoordinationKey(Keyspace, "cfg");
        var put = new EtcdPutRequest { Key = Keys.ForKey(key, EtcdKeys.Records), Value = [1] };
        await server.PutAsync(put, TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await service.TakeAsync(key, null, TestContext.Current.CancellationToken)
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.True(exception.OutcomeUnknown);
    }

    #endregion

    #region ListAsync Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task ListAsync_APageOfThePrefixesOwnRecord_ContinuesAfterItsClosingSlash(
        string release
    )
    {
        var (_, service) = Setup.Create(release);
        var cancellationToken = TestContext.Current.CancellationToken;
        var prefix = new CoordinationKey(Keyspace, "cfg");
        var child = new CoordinationKey(Keyspace, "cfg", "a");
        await service.CreateAsync(
            prefix,
            (byte[])[1],
            RecordLifetime.Persistent,
            null,
            cancellationToken
        );
        await service.CreateAsync(
            child,
            (byte[])[2],
            RecordLifetime.Persistent,
            null,
            cancellationToken
        );
        var firstPage = new RecordPageRequest(1);

        var first = await service.ListAsync(prefix, firstPage, null, cancellationToken);
        var secondPage = new RecordPageRequest(1) { ContinuationToken = first.ContinuationToken };
        var second = await service.ListAsync(prefix, secondPage, null, cancellationToken);

        var firstRecord = Assert.Single(first.Records);
        var secondRecord = Assert.Single(second.Records);
        Assert.Equal(prefix.Segments, firstRecord.Key.Segments);
        Assert.Equal("/", first.ContinuationToken);
        Assert.Equal(child.Segments, secondRecord.Key.Segments);
        Assert.Null(second.ContinuationToken);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task ListAsync_TheLargestValuesPastMaxResponseBytes_GivesShortPagesThatContinue(
        string release
    )
    {
        const int maxResponseBytes =
            EtcdRecordPages.AnswerOverheadBytes + (2 * EtcdRecordPages.MaxListedRecordBytes);
        const int count = 3;
        const int pageLimit = 10;
        var single = servers.Single(release);
        var (_, service) = Setup.CreateAt(single.Endpoints, maxResponseBytes);
        var cancellationToken = TestContext.Current.CancellationToken;
        var prefix = new CoordinationKey(Keyspace, "big");
        var firstKey = new CoordinationKey(Keyspace, "big", 0);
        var secondKey = new CoordinationKey(Keyspace, "big", 1);
        var thirdKey = new CoordinationKey(Keyspace, "big", 2);
        var value = new byte[CoordinationLimits.MaxValueLength];
        for (var index = 0; index < count; index++)
        {
            var key = new CoordinationKey(Keyspace, "big", index);
            await service.CreateAsync(
                key,
                value,
                RecordLifetime.Persistent,
                null,
                cancellationToken
            );
        }

        var firstPage = new RecordPageRequest(pageLimit);
        var first = await service.ListAsync(prefix, firstPage, null, cancellationToken);
        var secondPage = new RecordPageRequest(pageLimit)
        {
            ContinuationToken = first.ContinuationToken,
        };
        var second = await service.ListAsync(prefix, secondPage, null, cancellationToken);

        Assert.Collection(
            first.Records,
            x => Assert.Equal(firstKey, x.Key),
            x => Assert.Equal(secondKey, x.Key)
        );
        Assert.NotNull(first.ContinuationToken);
        var last = Assert.Single(second.Records);
        Assert.Equal(thirdKey, last.Key);
        Assert.Null(second.ContinuationToken);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task ListAsync_KeysOfPartitionDepths_ListsEachAtItsDepthUnderThePrefixAtAnyDepth(
        string release
    )
    {
        var (_, service) = Setup.Create(release);
        var cancellationToken = TestContext.Current.CancellationToken;
        var prefix = new CoordinationKey(Keyspace, "part");
        var partitionedPrefix = prefix with { PartitionDepth = 1 };
        var child = new CoordinationKey(Keyspace, "part", "a");
        var partitionedChild = child with { PartitionDepth = 2 };
        CoordinationKey[] written = [prefix, partitionedPrefix, child, partitionedChild];
        foreach (var key in written)
        {
            await service.CreateAsync(
                key,
                (byte[])[1],
                RecordLifetime.Persistent,
                null,
                cancellationToken
            );
        }

        var page = new RecordPageRequest(10);

        var listed = await service.ListAsync(prefix, page, null, cancellationToken);
        var partitionedListed = await service.ListAsync(
            partitionedPrefix,
            page,
            null,
            cancellationToken
        );
        var listedKeys = new List<CoordinationKey>(listed.Records.Length);
        var readKeys = new List<CoordinationKey>(listed.Records.Length);
        foreach (var record in listed.Records)
        {
            listedKeys.Add(record.Key);
            var read = await service.ReadAsync(record.Key, null, cancellationToken);
            Assert.NotNull(read);
            readKeys.Add(read.Key);
        }

        var partitionedKeys = new List<CoordinationKey>(partitionedListed.Records.Length);
        foreach (var record in partitionedListed.Records)
        {
            partitionedKeys.Add(record.Key);
        }

        Assert.Equal(written, listedKeys);
        Assert.Equal(written, readKeys);
        Assert.Equal(written, partitionedKeys);
    }

    [Fact]
    public async Task ListAsync_ATokenNoListingIssued_Throws()
    {
        var (_, service) = Setup.CreateUnreached();
        var prefix = new CoordinationKey(Keyspace, "cfg");
        var page = new RecordPageRequest(1) { ContinuationToken = "tcfg" };

        var exception = await Assert.ThrowsAsync<ArgumentException>(async () =>
            await service.ListAsync(prefix, page, null, TestContext.Current.CancellationToken)
        );

        Assert.Equal("page", exception.ParamName);
    }

    #endregion
}
