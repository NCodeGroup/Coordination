// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Tests;

public sealed class ConsulProfileTests
{
    #region Constructor Tests

    [Theory]
    [InlineData("Consul")]
    [InlineData("consul--cluster")]
    public void Constructor_InvalidName_Throws(string name)
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            new ConsulProfile(
                name,
                Guarantees.LinearizableAcrossFailover,
                Guarantees.Durable,
                minimumServers: 3
            )
        );

        Assert.Equal("name", exception.ParamName);
        Assert.Contains($"'{name}' is not a name", exception.Message);
    }

    [Fact]
    public void Constructor_NameTooLong_Throws()
    {
        var name = new string('a', 129);

        var exception = Assert.Throws<ArgumentException>(() =>
            new ConsulProfile(
                name,
                Guarantees.LinearizableAcrossFailover,
                Guarantees.Durable,
                minimumServers: 3
            )
        );

        Assert.Equal("name", exception.ParamName);
        Assert.Contains("is at most 128 characters", exception.Message);
    }

    [Fact]
    public void Constructor_NameOf128Characters_KeepsTheName()
    {
        var name = new string('a', 128);

        var profile = new ConsulProfile(
            name,
            Guarantees.LinearizableAcrossFailover,
            Guarantees.Durable,
            minimumServers: 3
        );

        Assert.Equal(name, profile.Name);
    }

    [Fact]
    public void Constructor_NullName_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulProfile(
                null!,
                Guarantees.LinearizableAcrossFailover,
                Guarantees.Durable,
                minimumServers: 3
            )
        );

        Assert.Equal("name", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullConsistency_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulProfile("consul", null!, Guarantees.Durable, minimumServers: 3)
        );

        Assert.Equal("consistency", exception.ParamName);
    }

    [Fact]
    public void Constructor_NotAConsistencyGuarantee_Throws()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            new ConsulProfile("consul", Guarantees.Durable, Guarantees.Durable, minimumServers: 3)
        );

        Assert.Equal("consistency", exception.ParamName);
        Assert.Contains("'durability.durable' is not a consistency guarantee", exception.Message);
    }

    [Fact]
    public void Constructor_NullDurability_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulProfile(
                "consul",
                Guarantees.LinearizableAcrossFailover,
                null!,
                minimumServers: 3
            )
        );

        Assert.Equal("durability", exception.ParamName);
    }

    [Fact]
    public void Constructor_NotADurabilityGuarantee_Throws()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            new ConsulProfile(
                "consul",
                Guarantees.LinearizableAcrossFailover,
                Guarantees.CallerClock,
                minimumServers: 3
            )
        );

        Assert.Equal("durability", exception.ParamName);
        Assert.Contains("is not a durability guarantee", exception.Message);
    }

    [Fact]
    public void Constructor_NoServers_Throws()
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ConsulProfile(
                "consul",
                Guarantees.LinearizableAcrossFailover,
                Guarantees.Durable,
                minimumServers: 0
            )
        );

        Assert.Equal("minimumServers", exception.ParamName);
    }

    #endregion

    #region Cluster Property Tests

    [Fact]
    public void Cluster_Always_IsNamedConsulCluster()
    {
        var profile = ConsulProfiles.Cluster;

        Assert.Equal("consul-cluster", profile.Name);
    }

    [Fact]
    public void Cluster_Always_IsLinearizableAcrossFailover()
    {
        var profile = ConsulProfiles.Cluster;

        Assert.Equal(Guarantees.LinearizableAcrossFailover, profile.Consistency);
    }

    [Fact]
    public void Cluster_Always_IsDurable()
    {
        var profile = ConsulProfiles.Cluster;

        Assert.Equal(Guarantees.Durable, profile.Durability);
    }

    [Fact]
    public void Cluster_Always_RequiresThreeServers()
    {
        var profile = ConsulProfiles.Cluster;

        Assert.Equal(3, profile.MinimumServers);
    }

    #endregion

    #region SingleServer Property Tests

    [Fact]
    public void SingleServer_Always_IsNamedConsulSingleServer()
    {
        var profile = ConsulProfiles.SingleServer;

        Assert.Equal("consul-single-server", profile.Name);
    }

    [Fact]
    public void SingleServer_Always_IsLinearizableUntilFailover()
    {
        var profile = ConsulProfiles.SingleServer;

        Assert.Equal(Guarantees.LinearizableUntilFailover, profile.Consistency);
    }

    [Fact]
    public void SingleServer_Always_IsDurable()
    {
        var profile = ConsulProfiles.SingleServer;

        Assert.Equal(Guarantees.Durable, profile.Durability);
    }

    [Fact]
    public void SingleServer_Always_RequiresOneServer()
    {
        var profile = ConsulProfiles.SingleServer;

        Assert.Equal(1, profile.MinimumServers);
    }

    #endregion

    #region ToString Tests

    [Fact]
    public void ToString_Always_ReturnsTheName()
    {
        var profile = ConsulProfiles.Cluster;

        var text = profile.ToString();

        Assert.Equal("consul-cluster", text);
    }

    #endregion
}
