using System;
using System.Threading;

namespace OpenDMA.Remote
{
    /// <summary>
    /// Associates an application activity with OpenDMA requests for auditing.
    /// </summary>
    public static class AuditCorrelation
    {
        internal const string HeaderName = "X-Correlation-ID";
        private static readonly AsyncLocal<Scope?> Current = new AsyncLocal<Scope?>();

        internal static string? HeaderValue => Current.Value?.HeaderValue;

        /// <summary>
        /// Sets the audit correlation ID for OpenDMA requests in the current execution context.
        /// Dispose the returned scope to restore the previous ID.
        /// </summary>
        /// <param name="correlationId">The caller's original activity identifier.</param>
        public static IDisposable BeginScope(string correlationId)
        {
            if (correlationId == null)
            {
                throw new ArgumentNullException(nameof(correlationId));
            }

            if (correlationId.Length == 0 || correlationId[0] == ' ' || correlationId[correlationId.Length - 1] == ' ')
            {
                throw new ArgumentException("The audit correlation ID must be non-empty and cannot start or end with a space.", nameof(correlationId));
            }

            foreach (char character in correlationId)
            {
                if (character < ' ' || character > '~')
                {
                    throw new ArgumentException("The audit correlation ID must contain visible ASCII characters with optional internal spaces.", nameof(correlationId));
                }
            }

            var scope = new Scope(correlationId, Current.Value);
            Current.Value = scope;
            return scope;
        }

        private sealed class Scope : IDisposable
        {
            private readonly Scope? _previous;

            internal Scope(string headerValue, Scope? previous)
            {
                HeaderValue = headerValue;
                _previous = previous;
            }

            internal string HeaderValue { get; }

            public void Dispose()
            {
                if (ReferenceEquals(Current.Value, this))
                {
                    Current.Value = _previous;
                }
            }
        }
    }
}
