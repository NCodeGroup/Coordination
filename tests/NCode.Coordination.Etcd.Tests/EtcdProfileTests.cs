// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Tests;

public sealed class EtcdProfileTests
{
    #region Constructor Tests

    [Theory]
    [InlineData("Etcd")]
    [InlineData("etcd--cluster")]
    public void Constructor_InvalidName_Throws(string name)
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            new EtcdProfile(name, Guarantees.LinearizableAcrossFailover, minimumVotingMembers: 3)
        );

        Assert.Equal("name", exception.ParamName);
        Assert.Contains($"'{name}' is not a name", exception.Message);
    }

    [Fact]
    public void Constructor_NameTooLong_Throws()
    {
        var name = new string('a', 129);

        var exception = Assert.Throws<ArgumentException>(() =>
            new EtcdProfile(name, Guarantees.LinearizableAcrossFailover, minimumVotingMembers: 3)
        );

        Assert.Equal("name", exception.ParamName);
        Assert.Contains("is at most 128 characters", exception.Message);
    }

    [Fact]
    public void Constructor_NameOf128Characters_KeepsTheName()
    {
        var name = new string('a', 128);

        var profile = new EtcdProfile(
            name,
            Guarantees.LinearizableAcrossFailover,
            minimumVotingMembers: 3
        );

        Assert.Equal(name, profile.Name);
    }

    [Fact]
    public void Constructor_NullName_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdProfile(null!, Guarantees.LinearizableAcrossFailover, minimumVotingMembers: 3)
        );

        Assert.Equal("name", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullConsistency_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdProfile("etcd", null!, minimumVotingMembers: 3)
        );

        Assert.Equal("consistency", exception.ParamName);
    }

    [Fact]
    public void Constructor_NotAConsistencyGuarantee_Throws()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            new EtcdProfile("etcd", Guarantees.Durable, minimumVotingMembers: 3)
        );

        Assert.Equal("consistency", exception.ParamName);
        Assert.Contains("'durability.durable' is not a consistency guarantee", exception.Message);
    }

    [Fact]
    public void Constructor_NoVotingMembers_Throws()
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            new EtcdProfile("etcd", Guarantees.LinearizableAcrossFailover, minimumVotingMembers: 0)
        );

        Assert.Equal("minimumVotingMembers", exception.ParamName);
    }

    #endregion

    #region Cluster Property Tests

    [Fact]
    public void Cluster_Always_IsNamedEtcdCluster()
    {
        var profile = EtcdProfiles.Cluster;

        Assert.Equal("etcd-cluster", profile.Name);
    }

    [Fact]
    public void Cluster_Always_IsLinearizableAcrossFailover()
    {
        var profile = EtcdProfiles.Cluster;

        Assert.Equal(Guarantees.LinearizableAcrossFailover, profile.Consistency);
    }

    [Fact]
    public void Cluster_Always_RequiresThreeVotingMembers()
    {
        var profile = EtcdProfiles.Cluster;

        Assert.Equal(3, profile.MinimumVotingMembers);
    }

    #endregion

    #region SingleMember Property Tests

    [Fact]
    public void SingleMember_Always_IsNamedEtcdSingleMember()
    {
        var profile = EtcdProfiles.SingleMember;

        Assert.Equal("etcd-single-member", profile.Name);
    }

    [Fact]
    public void SingleMember_Always_IsLinearizableUntilFailover()
    {
        var profile = EtcdProfiles.SingleMember;

        Assert.Equal(Guarantees.LinearizableUntilFailover, profile.Consistency);
    }

    [Fact]
    public void SingleMember_Always_RequiresOneVotingMember()
    {
        var profile = EtcdProfiles.SingleMember;

        Assert.Equal(1, profile.MinimumVotingMembers);
    }

    #endregion

    #region ToString Tests

    [Fact]
    public void ToString_Always_ReturnsTheName()
    {
        var profile = EtcdProfiles.Cluster;

        var text = profile.ToString();

        Assert.Equal("etcd-cluster", text);
    }

    #endregion
}
