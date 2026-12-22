// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.RegularExpressions;

namespace NCode.Coordination;

// A sealed record class, not a readonly record struct: a struct's default instance would skip the
// constructor's validation.
/// <summary>
/// The deployment a Consul provider declares: the consistency and the durability it claims and the fewest servers its
/// probe requires.
/// </summary>
/// <remarks>
/// Two profiles are equal when all their values are equal. A name is lowercase letters and digits, with a single '.'
/// or '-' between them, and at most 128 characters. The provider's declaration names the profile. A host on a
/// dev-mode agent, which keeps its data in memory, passes a profile of its own that declares
/// <c>durability.volatile</c>.
/// </remarks>
public sealed partial record ConsulProfile
{
    /// <summary>
    /// The longest profile name, in characters.
    /// </summary>
    private const int MaxNameLength = 128;

    /// <summary>
    /// The prefix of the name of every consistency guarantee.
    /// </summary>
    private const string ConsistencyPrefix = "consistency.";

    /// <summary>
    /// The prefix of the name of every durability guarantee.
    /// </summary>
    private const string DurabilityPrefix = "durability.";

    /// <summary>
    /// Matches a name: lowercase letters and digits, with a single '.' or '-' between them.
    /// </summary>
    [GeneratedRegex(@"^[a-z0-9]+(?:[.-][a-z0-9]+)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();

    /// <summary>
    /// Creates a profile.
    /// </summary>
    /// <param name="name">
    /// The name: lowercase letters and digits, with a single '.' or '-' between them, at most 128 characters.
    /// </param>
    /// <param name="consistency">
    /// The consistency guarantee that the provider declares, whose name starts with <c>consistency.</c>.
    /// </param>
    /// <param name="durability">
    /// The durability guarantee that the provider declares, whose name starts with <c>durability.</c>.
    /// </param>
    /// <param name="minimumServers">The fewest servers that the probe requires, at least 1.</param>
    /// <exception cref="ArgumentNullException">The name, the consistency or the durability is null.</exception>
    /// <exception cref="ArgumentException">
    /// The name is not a valid name, the consistency is not a consistency guarantee, or the durability is not a
    /// durability guarantee.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">The number of servers is below 1.</exception>
    public ConsulProfile(
        string name,
        Guarantee consistency,
        Guarantee durability,
        int minimumServers
    )
    {
        ArgumentNullException.ThrowIfNull(name);

        if (name.Length > MaxNameLength)
        {
            throw new ArgumentException(
                $"A name is at most {MaxNameLength} characters, and this one has {name.Length}.",
                nameof(name)
            );
        }

        if (!NamePattern().IsMatch(name))
        {
            throw new ArgumentException(
                $"'{name}' is not a name: use lowercase letters and digits, with a single '.' or '-' between them.",
                nameof(name)
            );
        }

        ArgumentNullException.ThrowIfNull(consistency);

        if (!consistency.Name.StartsWith(ConsistencyPrefix, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"'{consistency.Name}' is not a consistency guarantee: its name starts with '{ConsistencyPrefix}'.",
                nameof(consistency)
            );
        }

        ArgumentNullException.ThrowIfNull(durability);

        if (!durability.Name.StartsWith(DurabilityPrefix, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"'{durability.Name}' is not a durability guarantee: its name starts with '{DurabilityPrefix}'.",
                nameof(durability)
            );
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(minimumServers, 1);

        Name = name;
        Consistency = consistency;
        Durability = durability;
        MinimumServers = minimumServers;
    }

    /// <summary>
    /// Gets the name of the profile.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the consistency guarantee that the provider declares.
    /// </summary>
    public Guarantee Consistency { get; }

    /// <summary>
    /// Gets the durability guarantee that the provider declares.
    /// </summary>
    public Guarantee Durability { get; }

    /// <summary>
    /// Gets the fewest servers that the probe requires.
    /// </summary>
    public int MinimumServers { get; }

    /// <summary>
    /// Returns the name of the profile.
    /// </summary>
    /// <returns>The name.</returns>
    public override string ToString() => Name;
}
