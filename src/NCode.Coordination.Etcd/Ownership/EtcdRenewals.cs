// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Ownership;

/// <summary>
/// The rule that the renewals of leases, semaphore slots and leaderships share: a grant bound to a session lives as its
/// session does, so it has no time to live to renew.
/// </summary>
internal static class EtcdRenewals
{
    /// <summary>
    /// The message of the failure of a renewal of a grant bound to a session, which lives as its session does.
    /// </summary>
    public const string BoundToSessionMessage =
        "A grant bound to a session lives as its session does, so it has no time to live to renew.";

    /// <summary>
    /// Refuses to renew a grant bound to a session, which lives as its session does.
    /// </summary>
    /// <param name="terms">The terms of the grant to renew.</param>
    /// <param name="parameterName">The name of the parameter that holds the grant.</param>
    /// <exception cref="ArgumentException">The terms bind the grant to a session.</exception>
    public static void ThrowIfBoundToSession(LeaseTerms terms, string parameterName)
    {
        if (terms.IsBoundToSession)
        {
            throw new ArgumentException(BoundToSessionMessage, parameterName);
        }
    }
}
