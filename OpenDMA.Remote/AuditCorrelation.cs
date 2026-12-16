using System;
using System.Globalization;
using System.Text;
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
        private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);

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

            // Serialize one RFC 9651 Display String.
            var encoded = new StringBuilder("%\"");
            foreach (byte value in StrictUtf8.GetBytes(correlationId))
            {
                if (value < 0x20 || value >= 0x7f || value == '"' || value == '%')
                {
                    encoded.Append('%').Append(value.ToString("x2", CultureInfo.InvariantCulture));
                }
                else
                {
                    encoded.Append((char)value);
                }
            }
            encoded.Append('"');

            var scope = new Scope(encoded.ToString(), Current.Value);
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
