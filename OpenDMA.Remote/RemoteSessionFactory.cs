using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using OpenDMA.Api;
using OpenDMA.Remote.Connection;
using OpenDMA.Remote.Implementations;

namespace OpenDMA.Remote
{
    /// <summary>
    /// Factory for creating remote OpenDMA sessions
    /// </summary>
    public static class RemoteSessionFactory
    {
        /// <summary>
        /// Connects to an OpenDMA REST service and returns a session
        /// </summary>
        /// <param name="endpoint">Base URL of the OpenDMA service (e.g., "http://localhost:8080/opendma")</param>
        /// <param name="username">Optional username for Basic authentication</param>
        /// <param name="password">Optional password for Basic authentication</param>
        /// <param name="requestTraceLevel">Trace level: 0=none, 1=urls, 2=timing, 3=responses</param>
        /// <returns>An IOdmaSession connected to the remote service</returns>
        public static IOdmaSession Connect(
            string endpoint,
            string? username = null,
            string? password = null,
            int requestTraceLevel = 0)
        {
            return Connect(new RemoteConnection(endpoint, username, password, requestTraceLevel));
        }

        /// <summary>
        /// Connects over HTTPS using an OAuth 2.0 access token.
        /// </summary>
        public static IOdmaSession ConnectWithAccessToken(string endpoint, string accessToken, int requestTraceLevel = 0)
        {
            if (accessToken == null)
            {
                throw new ArgumentNullException(nameof(accessToken));
            }
            return Connect(new RemoteConnection(endpoint, requestTraceLevel, accessToken, null));
        }

        /// <summary>
        /// Connects over HTTPS using an application-provided OAuth 2.0 access token.
        /// </summary>
        /// <param name="endpoint">Base HTTPS URL of the OpenDMA service.</param>
        /// <param name="tokenProvider">Async provider invoked on a thread pool thread. Receives true
        /// when the server rejects the current Bearer token and the client needs a replacement.</param>
        /// <param name="requestTraceLevel">Trace level: 0=none, 1=urls, 2=timing, 3=responses.</param>
        public static IOdmaSession ConnectWithTokenProvider(
            string endpoint, Func<bool, Task<string>> tokenProvider, int requestTraceLevel = 0)
        {
            if (tokenProvider == null)
            {
                throw new ArgumentNullException(nameof(tokenProvider));
            }
            return Connect(new RemoteConnection(endpoint, requestTraceLevel, null, tokenProvider));
        }

        private static IOdmaSession Connect(RemoteConnection connection)
        {
            try
            {
                var descriptor = connection.GetServiceDescriptorAsync().GetAwaiter().GetResult();
                connection.ConfigureServiceVersion(descriptor.ServiceVersion);

                var repositories = descriptor.Repositories.Select(r => new OdmaId(r)).ToList();
                var queryLanguages = descriptor.SupportedQueryLanguages.Select(OdmaQName.FromString).ToList();

                return new RemoteSession(
                    connection,
                    descriptor.OpendmaVersion,
                    descriptor.ServiceVersion,
                    repositories,
                    queryLanguages);
            }
            catch
            {
                connection.Dispose();
                throw;
            }
        }
    }
}
