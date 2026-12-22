# Copyright © NCode Group
# SPDX-License-Identifier: Apache-2.0

<#
.SYNOPSIS
    Sets up the shell for this repository's gate: the RESP, PostgreSQL, etcd and Consul tests run against servers
    in Docker.

.DESCRIPTION
    AGENTS.md's Landing section names this script as its prelude, so /ship-plan, /run-issues, /address-feedback,
    /run-feedback, executors and coordinators dot-source it before the gate and each Done-when command. It sets
    NCODE_COORDINATION_RESP_SERVERS, NCODE_COORDINATION_POSTGRESQL_SERVERS, NCODE_COORDINATION_ETCD_SERVERS and
    NCODE_COORDINATION_CONSUL_SERVERS to docker, as .github/workflows/ci.yml does, unless the shell already sets them,
    so build/dod.ps1's Test stage runs the RESP, PostgreSQL, etcd and Consul suites against servers Testcontainers
    starts in Docker and its Coverage stage counts them. Without those servers the suites skip and coverage falls
    below the gate's thresholds. Docker must be running.

.EXAMPLE
    . ./build/env.ps1
#>
if (-not $env:NCODE_COORDINATION_RESP_SERVERS) { $env:NCODE_COORDINATION_RESP_SERVERS = 'docker' }
if (-not $env:NCODE_COORDINATION_POSTGRESQL_SERVERS) { $env:NCODE_COORDINATION_POSTGRESQL_SERVERS = 'docker' }
if (-not $env:NCODE_COORDINATION_ETCD_SERVERS) { $env:NCODE_COORDINATION_ETCD_SERVERS = 'docker' }
if (-not $env:NCODE_COORDINATION_CONSUL_SERVERS) { $env:NCODE_COORDINATION_CONSUL_SERVERS = 'docker' }
