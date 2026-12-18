using System;
using System.Collections.Generic;

namespace SplatCollision
{
    /// <summary>Instance-owned, engine-independent registry. No consumer or global scene references.</summary>
    public sealed class CollisionContext : IDisposable
    {
        internal struct Entry
        {
            internal long Id, SnapshotRevision;
            internal ICollisionProvider Provider;
            internal CollisionProviderSnapshot Snapshot;
        }

        internal sealed class Lease
        {
            internal Entry[] Entries = new Entry[8];
            internal int Count, Revision;
            internal long Serial;
            internal bool Active;
        }

        readonly List<Entry> providers = new List<Entry>();
        readonly Stack<Lease> pool = new Stack<Lease>();
        long nextId, serial;
        int revision;
        bool disposed;

        /// <summary>Number of registered providers, not the number of ready or spatially relevant sources.</summary>
        public int ProviderCount => providers.Count;

        /// <summary>Registers by object identity and returns a stable ID. Re-registration is idempotent; new registrations invalidate live scopes.</summary>
        public long Register(ICollisionProvider provider)
        {
            if (disposed)
                throw new ObjectDisposedException(nameof(CollisionContext));
            if (provider == null)
                throw new ArgumentNullException(nameof(provider));

            for (int i = 0; i < providers.Count; i++)
                if (ReferenceEquals(providers[i].Provider, provider))
                    return providers[i].Id;

            long id = ++nextId;
            providers.Add(new Entry { Id = id, Provider = provider });
            revision++;
            return id;
        }

        /// <summary>Removes a provider by identity. A removal invalidates live scopes; unknown providers are ignored.</summary>
        public void Unregister(ICollisionProvider provider)
        {
            for (int i = 0; i < providers.Count; i++)
                if (ReferenceEquals(providers[i].Provider, provider))
                {
                    providers.RemoveAt(i);
                    revision++;
                    return;
                }
        }

        /// <summary>Borrows a filtered synchronous query scope. The caller must dispose it, preferably with using.</summary>
        /// <param name="filter">Layer/trigger/owner policy. Use CollisionFilter.All for all layers; default(CollisionFilter) has a zero mask.</param>
        /// <returns>A pooled scope valid only for this operation, before provider changes, simulation or geometry mutation.</returns>
        /// <remarks>Do not retain across frames, await or yield. Dispose returns its lease and clears snapshot references.
        /// Leaking a scope loses pool reuse and may retain snapshots; IsValid is not a cross-frame safety guarantee.
        /// Captures each provider once; may throw if a provider capture throws.</remarks>
        public CollisionQueryScope BeginQuery(CollisionFilter filter)
        {
            if (disposed)
                throw new ObjectDisposedException(nameof(CollisionContext));

            var lease = pool.Count == 0 ? new Lease() : pool.Pop();
            if (lease.Entries.Length < providers.Count)
                Array.Resize(ref lease.Entries, Math.Max(providers.Count, lease.Entries.Length * 2));

            lease.Revision = revision;
            lease.Count = providers.Count;
            lease.Serial = ++serial;
            lease.Active = true;

            try
            {
                for (int i = 0; i < lease.Count; i++)
                {
                    var e = providers[i];
                    e.Snapshot = e.Provider.Capture() ?? MissingProviderSnapshot.Instance;
                    e.SnapshotRevision = e.Snapshot.Revision;
                    lease.Entries[i] = e;
                }
            }
            catch
            {
                Release(lease, lease.Serial);
                throw;
            }

            return new CollisionQueryScope(this, lease, lease.Serial, filter);
        }

        /// <summary>Borrows an all-layers, non-trigger scope. Must be disposed; use using. It must not cross a frame, await/yield or simulation.</summary>
        public CollisionQueryScope BeginQuery() => BeginQuery(CollisionFilter.All);

        internal bool Valid(Lease lease, long id)
        {
            if (disposed || lease == null || !lease.Active || lease.Serial != id || lease.Revision != revision)
                return false;

            for (int i = 0; i < lease.Count; i++)
                if (lease.Entries[i].Snapshot.Revision != lease.Entries[i].SnapshotRevision)
                    return false;

            return true;
        }

        internal void Release(Lease lease, long id)
        {
            if (lease == null || !lease.Active || lease.Serial != id)
                return;

            Array.Clear(lease.Entries, 0, lease.Count);
            lease.Active = false;
            lease.Count = 0;
            if (!disposed)
                pool.Push(lease);
        }

        public void Dispose()
        {
            disposed = true;
            providers.Clear();
            pool.Clear();
            revision++;
        }
    }

    /// <summary>Synchronous pooled lease; copies share ownership. Disposing one copy invalidates all copies and derived deferred-hit access.</summary>
    public readonly struct CollisionQueryScope : IDisposable
    {
        readonly CollisionContext context;
        readonly CollisionContext.Lease lease;
        readonly long serial;
        readonly CollisionFilter filter;

        internal CollisionQueryScope(CollisionContext context, CollisionContext.Lease lease, long serial, CollisionFilter filter)
        {
            this.context = context;
            this.lease = lease;
            this.serial = serial;
            this.filter = filter;
        }

        /// <summary>Whether the lease and provider revisions are still current. This does not detect every forbidden cross-frame or world-mutation use.</summary>
        public bool IsValid => context != null && context.Valid(lease, serial);

        bool Included(CollisionProviderSnapshot p) => p != null && (p.Layer < 0 || (filter.LayerMask & (1 << p.Layer)) != 0) && (!p.IsTrigger || filter.IncludeTriggers) && (filter.IgnoreOwner == null || !ReferenceEquals(p.Owner, filter.IgnoreOwner));

        /// <summary>Finds the nearest hit after validating every spatial candidate.</summary>
        /// <param name="ray">World-space request with nonnegative world distance and normalized finite direction.</param>
        /// <param name="hit">Authoritative only for Complete with found=true. Deferred normal access needs this same live scope.</param>
        /// <param name="found">Complete/false is a proven miss. For any other status, do not interpret outputs as a miss or partial success.</param>
        /// <returns>Complete, or an explicit invalid/stale/unavailable/unsupported/budget failure.</returns>
        /// <remarks>NeedNormal resolves only the winning hit in this scope; combined solid exits may be Unsupported.</remarks>
        public CollisionQueryStatus Raycast(in CollisionRayRequest ray, out CollisionHit hit, out bool found)
        {
            hit = default;
            found = false;

            if (!IsValid)
                return CollisionQueryStatus.Stale;
            if (!ray.IsValid)
                return CollisionQueryStatus.InvalidInput;

            // Every candidate must be ready, including candidates behind a nearer hit.
            int candidates = 0;
            for (int i = 0; i < lease.Count; i++)
            {
                var provider = lease.Entries[i].Snapshot;
                if (!Included(provider) || !provider.Bounds.IntersectsRay(ray.Origin, ray.Direction, ray.MaxDistance))
                    continue;

                candidates++;
                if (provider.Status != CollisionQueryStatus.Complete)
                    return provider.Status;
            }

            if (ray.ExitSolid && candidates > 1)
                return CollisionQueryStatus.Unsupported;

            for (int i = 0; i < lease.Count; i++)
            {
                var entry = lease.Entries[i];
                var provider = entry.Snapshot;
                if (!Included(provider) || !provider.Bounds.IntersectsRay(ray.Origin, ray.Direction, ray.MaxDistance))
                    continue;

                var request = new CollisionRayRequest(ray.Origin, ray.Direction, ray.MaxDistance, ray.ExitSolid);
                var status = provider.Raycast(request, filter, out var candidate, out bool present);
                if (status != CollisionQueryStatus.Complete)
                    return status;
                if (!IsValid)
                    return CollisionQueryStatus.Stale;
                if (!present || found && candidate.Distance >= hit.Distance)
                    continue;

                candidate.ProviderId = entry.Id;
                candidate.Context = context;
                candidate.ScopeId = serial;
                candidate.Entry = i;
                candidate.Ray = request;

                hit = candidate;
                found = true;
            }

            if (!IsValid)
                return CollisionQueryStatus.Stale;

            // Deferred normals belong only to the winning hit in this same scope.
            if (found && ray.NeedNormal && !hit.HasNormal)
            {
                var status = GetNormal(hit, out var normal);
                if (status != CollisionQueryStatus.Complete)
                    return status;
                if (!IsValid)
                    return CollisionQueryStatus.Stale;

                hit.Normal = normal;
                hit.HasNormal = true;
            }

            return CollisionQueryStatus.Complete;
        }

        /// <summary>Resolves a hit normal only within its original live scope/provider/ray provenance. Containing hits are Unsupported; foreign or expired hits are Stale.</summary>
        public CollisionQueryStatus GetNormal(in CollisionHit hit, out SvoVector3 normal)
        {
            normal = default;

            if (!IsValid ||
                !ReferenceEquals(hit.Context, context) ||
                hit.ScopeId != serial ||
                hit.Entry < 0 ||
                hit.Entry >= lease.Count ||
                hit.ProviderId != lease.Entries[hit.Entry].Id)
                return CollisionQueryStatus.Stale;

            if (hit.Kind == CollisionHitKind.Containing)
                return CollisionQueryStatus.Unsupported;

            var provider = lease.Entries[hit.Entry].Snapshot;
            if (provider.Status != CollisionQueryStatus.Complete)
                return provider.Status;

            var status = provider.GetNormal(hit, out normal);
            return IsValid ? status : CollisionQueryStatus.Stale;
        }

        /// <summary>Tests strict overlap against all relevant providers. Touching may be clear. Only Complete makes the overlap output authoritative.</summary>
        public CollisionQueryStatus QueryOverlap(in CollisionShape shape, out bool overlap)
        {
            overlap = false;

            if (!IsValid)
                return CollisionQueryStatus.Stale;
            if (!shape.IsValid)
                return CollisionQueryStatus.InvalidInput;

            for (int i = 0; i < lease.Count; i++)
            {
                var p = lease.Entries[i].Snapshot;
                if (!Included(p) || !p.Bounds.Intersects(shape.Bounds))
                    continue;
                if (p.Status != CollisionQueryStatus.Complete)
                    return p.Status;

                var status = p.QueryOverlap(shape, filter, out bool local);
                if (status != CollisionQueryStatus.Complete)
                    return status;
                if (!IsValid)
                    return CollisionQueryStatus.Stale;

                overlap |= local;
            }

            return IsValid ? CollisionQueryStatus.Complete : CollisionQueryStatus.Stale;
        }

        /// <summary>Validates shape, readiness and required capabilities. May query backend candidates; later operations still validate their complete candidate set.</summary>
        public CollisionQueryStatus Validate(in CollisionShape shape, CollisionCapabilities required)
        {
            if (!IsValid)
                return CollisionQueryStatus.Stale;
            if (!shape.IsValid)
                return CollisionQueryStatus.InvalidInput;

            for (int i = 0; i < lease.Count; i++)
            {
                var p = lease.Entries[i].Snapshot;
                if (!Included(p) || !p.Bounds.Intersects(shape.Bounds))
                    continue;

                var status = p.ValidateShape(shape, filter, required);
                if (status != CollisionQueryStatus.Complete)
                    return status;
                if (!IsValid)
                    return CollisionQueryStatus.Stale;
            }
            return CollisionQueryStatus.Complete;
        }

        /// <summary>Iteratively corrects world-space position. Inspect Status AND Converged/residual fields; Complete alone does not prove convergence. No input shape is mutated.</summary>
        public CollisionResolveResult Resolve(in CollisionShape shape)
        {
            var result = new CollisionResolveResult();
            if (!IsValid)
            {
                result.Status = CollisionQueryStatus.Stale;
                return result;
            }
            if (!shape.IsValid)
            {
                result.Status = CollisionQueryStatus.InvalidInput;
                return result;
            }

            var position = shape.Center;
            for (int iteration = 0; iteration < 16; iteration++)
            {
                bool changed = false;
                for (int i = 0; i < lease.Count; i++)
                {
                    var p = lease.Entries[i].Snapshot;
                    var current = shape.At(position);
                    if (!Included(p) || !p.Bounds.Intersects(current.Bounds))
                        continue;
                    if (p.Status != CollisionQueryStatus.Complete)
                    {
                        result.Status = p.Status;
                        return result;
                    }

                    var status = p.ResolveCorrection(current, filter, out var push);
                    if (status != CollisionQueryStatus.Complete)
                    {
                        result.Status = status;
                        return result;
                    }
                    if (!IsValid)
                    {
                        result.Status = CollisionQueryStatus.Stale;
                        return result;
                    }
                    if (!push.IsFinite)
                    {
                        result.Status = CollisionQueryStatus.InvalidInput;
                        return result;
                    }
                    if (push.LengthSquared > 0)
                    {
                        position += push;
                        changed = true;
                    }
                }

                var check = EvaluateResidual(shape.At(position), out var overlap, out var tolerance);
                result.Status = check;
                result.Correction = position - shape.Center;
                result.ResidualOverlap = overlap;
                result.ResidualWithinTolerance = tolerance;

                if (check != CollisionQueryStatus.Complete)
                    return result;
                if (tolerance == CollisionToleranceState.Within)
                {
                    result.Converged = true;
                    return result;
                }
                if (!changed)
                    return result;
            }

            result.IterationLimitReached = true;
            result.Status = CollisionQueryStatus.BudgetExceeded;
            return result;
        }

        /// <summary>Evaluates strict overlap and tolerance separately. Incomplete or unknown evidence cannot prove convergence; inspect status before outputs.</summary>
        public CollisionQueryStatus EvaluateResidual(in CollisionShape shape, out CollisionResidualState overlap, out CollisionToleranceState tolerance)
        {
            overlap = CollisionResidualState.Clear;
            tolerance = CollisionToleranceState.Within;

            if (!shape.IsValid)
            {
                overlap = CollisionResidualState.Unknown;
                tolerance = CollisionToleranceState.Unknown;
                return CollisionQueryStatus.InvalidInput;
            }
            if (!IsValid)
            {
                overlap = CollisionResidualState.Unknown;
                tolerance = CollisionToleranceState.Unknown;
                return CollisionQueryStatus.Stale;
            }

            for (int i = 0; i < lease.Count; i++)
            {
                var p = lease.Entries[i].Snapshot;
                if (!Included(p) || !p.Bounds.Intersects(shape.Bounds))
                    continue;

                var status = p.EvaluateResidual(shape, filter, out var residual);
                if (!IsValid)
                {
                    overlap = CollisionResidualState.Unknown;
                    tolerance = CollisionToleranceState.Unknown;
                    return CollisionQueryStatus.Stale;
                }
                if (status != CollisionQueryStatus.Complete || residual.Overlap == CollisionResidualState.Unknown || residual.Tolerance == CollisionToleranceState.Unknown)
                {
                    overlap = CollisionResidualState.Unknown;
                    tolerance = CollisionToleranceState.Unknown;
                    return status == CollisionQueryStatus.Complete ? CollisionQueryStatus.Unsupported : status;
                }

                if (residual.Overlap == CollisionResidualState.Overlapping)
                    overlap = CollisionResidualState.Overlapping;
                if (residual.Tolerance == CollisionToleranceState.Exceeds)
                    tolerance = CollisionToleranceState.Exceeds;
            }

            return IsValid ? CollisionQueryStatus.Complete : CollisionQueryStatus.Stale;
        }

        /// <summary>Writes geometric velocity constraints into caller-owned storage. Count is authoritative only on Complete; BufferTooSmall is not a partial success.</summary>
        public CollisionQueryStatus QueryConstraints(in CollisionShape shape, Span<CollisionContactConstraint> contacts, out int count)
        {
            count = 0;

            if (!IsValid)
                return CollisionQueryStatus.Stale;
            if (!shape.IsValid)
                return CollisionQueryStatus.InvalidInput;

            for (int i = 0; i < lease.Count; i++)
            {
                var p = lease.Entries[i].Snapshot;
                if (!Included(p))
                    continue;
                var band = new CollisionShape(shape.Center, shape.Radius + p.ContactMargin, shape.Axis, shape.HalfSegment);
                if (!p.Bounds.Intersects(band.Bounds))
                    continue;
                if (p.Status != CollisionQueryStatus.Complete)
                    return p.Status;

                var status = p.QueryConstraints(shape, filter, contacts.Slice(count), out int n);
                if (status != CollisionQueryStatus.Complete)
                    return status;
                if (!IsValid)
                    return CollisionQueryStatus.Stale;
                if (n < 0 || n > contacts.Length - count)
                    return CollisionQueryStatus.InvalidInput;

                count += n;
            }

            return IsValid ? CollisionQueryStatus.Complete : CollisionQueryStatus.Stale;
        }

        /// <summary>Invalidates all copies and deferred hits and returns the cleared lease to its pool. Repeated disposal is harmless.</summary>
        public void Dispose() => context?.Release(lease, serial);
    }

    internal sealed class MissingProviderSnapshot : CollisionProviderSnapshot
    {
        internal static readonly MissingProviderSnapshot Instance = new MissingProviderSnapshot();

        public override CollisionQueryStatus Status => CollisionQueryStatus.Unavailable;

        public override CollisionBounds Bounds => default;

        public override int Layer => -1;

        public override CollisionQueryStatus Raycast(in CollisionRayRequest ray, in CollisionFilter filter, out CollisionHit hit, out bool found)
        {
            hit = default;
            found = false;
            return Status;
        }

        public override CollisionQueryStatus GetNormal(in CollisionHit hit, out SvoVector3 normal)
        {
            normal = default;
            return Status;
        }

        public override CollisionQueryStatus QueryOverlap(in CollisionShape shape, in CollisionFilter filter, out bool overlap)
        {
            overlap = false;
            return Status;
        }

        public override CollisionQueryStatus ResolveCorrection(in CollisionShape shape, in CollisionFilter filter, out SvoVector3 correction)
        {
            correction = default;
            return Status;
        }

        public override CollisionQueryStatus EvaluateResidual(in CollisionShape shape, in CollisionFilter filter, out CollisionResidual residual)
        {
            residual = default;
            return Status;
        }
    }

}
