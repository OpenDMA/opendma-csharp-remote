using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using OpenDMA.Api;

namespace OpenDMA.Remote.Connection
{
    /// <summary>
    /// Manages HTTP communication with the OpenDMA REST service
    /// </summary>
    public class RemoteConnection : IDisposable
    {
        private static readonly Regex BearerCredential = new Regex(@"\A[A-Za-z0-9._~+/-]+=*\z");

        private readonly HttpClient _httpClient;
        private readonly string _endpoint;
        private readonly int _traceLevel;
        private readonly string? _accessToken;
        private readonly Func<bool, Task<string>>? _tokenProvider;
        private bool _isServiceVersion09OrNewer;
        private bool _disposed;

        internal bool SupportsTypeLookup => _isServiceVersion09OrNewer;
        internal bool SupportsObjectPathLookup => _isServiceVersion09OrNewer;

        /// <summary>
        /// Creates a new remote connection
        /// </summary>
        /// <param name="endpoint">Base URL of the OpenDMA service (e.g., "http://localhost:8080/opendma")</param>
        /// <param name="username">Optional username for Basic authentication</param>
        /// <param name="password">Optional password for Basic authentication</param>
        /// <param name="traceLevel">Trace level: 0=none, 1=urls, 2=timing, 3=responses</param>
        public RemoteConnection(string endpoint, string? username = null, string? password = null, int traceLevel = 0)
            : this(endpoint, username, password, traceLevel, null, null)
        {
        }

        internal RemoteConnection(string endpoint, int traceLevel, string? accessToken, Func<bool, Task<string>>? tokenProvider)
            : this(endpoint, null, null, traceLevel, accessToken, tokenProvider)
        {
        }

        private RemoteConnection(string endpoint, string? username, string? password, int traceLevel,
            string? accessToken, Func<bool, Task<string>>? tokenProvider)
        {
            if ((accessToken != null || tokenProvider != null)
                && (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
                    || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)))
            {
                throw new ArgumentException("Bearer authentication requires an HTTP or HTTPS endpoint.", nameof(endpoint));
            }
            if (accessToken != null && !IsBearerCredential(accessToken))
            {
                throw new ArgumentException("Invalid Bearer access token.", nameof(accessToken));
            }

            _accessToken = accessToken;
            _tokenProvider = tokenProvider;
            _endpoint = endpoint.TrimEnd('/');
            _traceLevel = traceLevel;
            _httpClient = new HttpClient(new AuditCorrelationRedirectHandler(new HttpClientHandler { AllowAutoRedirect = false }));

            if (!string.IsNullOrEmpty(username) && !string.IsNullOrEmpty(password))
            {
                var authBytes = Encoding.UTF8.GetBytes($"{username}:{password}");
                var authHeader = Convert.ToBase64String(authBytes);
                _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", authHeader);
            }
        }

        /// <summary>
        /// Gets the service descriptor
        /// </summary>
        public async Task<ServiceDescriptorWireModel> GetServiceDescriptorAsync()
        {
            var url = $"{_endpoint}/";
            return await GetAsync<ServiceDescriptorWireModel>(url, null, null).ConfigureAwait(false);
        }

        /// <summary>
        /// Selects the request routes based on the server's advertised REST service version
        /// </summary>
        public void ConfigureServiceVersion(string? serviceVersion)
        {
            _isServiceVersion09OrNewer = Version.TryParse(serviceVersion?.Trim(), out var version)
                && (version.Major > 0 || version.Minor >= 9);
        }

        /// <summary>
        /// Gets repository information
        /// </summary>
        public async Task<ObjectWireModel> GetRepositoryAsync(OdmaId repositoryId, string? include = null)
        {
            var encodedRepositoryId = Uri.EscapeDataString(repositoryId.ToString());
            var url = _isServiceVersion09OrNewer
                ? $"{_endpoint}/repo?repoId={encodedRepositoryId}"
                : $"{_endpoint}/obj/{encodedRepositoryId}";
            return await GetAsync<ObjectWireModel>(AppendInclude(url, include), repositoryId, null).ConfigureAwait(false);
        }

        /// <summary>
        /// Gets an object
        /// </summary>
        public async Task<ObjectWireModel> GetObjectAsync(OdmaId repositoryId, OdmaId objectId, string? include = null)
        {
            var encodedRepositoryId = Uri.EscapeDataString(repositoryId.ToString());
            var encodedObjectId = Uri.EscapeDataString(objectId.ToString());
            var url = _isServiceVersion09OrNewer
                ? $"{_endpoint}/obj?repoId={encodedRepositoryId}&objId={encodedObjectId}"
                : $"{_endpoint}/obj/{encodedRepositoryId}/{encodedObjectId}";
            return await GetAsync<ObjectWireModel>(AppendInclude(url, include), repositoryId, objectId).ConfigureAwait(false);
        }

        internal async Task<ObjectWireModel> GetObjectByPathAsync(
            OdmaId repositoryId, string path, string? include)
        {
            var encodedRepositoryId = Uri.EscapeDataString(repositoryId.ToString());
            var encodedPath = Uri.EscapeDataString(path);
            var url = $"{_endpoint}/obj-by-path?repoId={encodedRepositoryId}&path={encodedPath}";

            try
            {
                return await GetAsync<ObjectWireModel>(AppendInclude(url, include), repositoryId).ConfigureAwait(false);
            }
            catch (OdmaObjectNotFoundException e)
            {
                throw new OdmaObjectNotFoundException(
                    $"Object at path `{path}` not found in repository `{repositoryId}`",
                    e, repositoryId, null!);
            }
        }

        internal async Task<ObjectWireModel> GetTypeAsync(OdmaId repositoryId, OdmaQName classOrAspectName)
        {
            var encodedRepositoryId = Uri.EscapeDataString(repositoryId.ToString());
            var encodedName = Uri.EscapeDataString(classOrAspectName.ToString());
            var url = $"{_endpoint}/type?repoId={encodedRepositoryId}&qname={encodedName}";

            try
            {
                return await GetAsync<ObjectWireModel>(url, repositoryId).ConfigureAwait(false);
            }
            catch (OdmaObjectNotFoundException e)
            {
                throw new OdmaObjectNotFoundException(
                    $"Class or aspect `{classOrAspectName}` not found in repository `{repositoryId}`",
                    e, repositoryId, null!);
            }
        }

        /// <summary>
        /// Executes a search
        /// </summary>
        public async Task<SearchResponseWireModel> SearchAsync(OdmaId repositoryId, OdmaQName language, string query)
        {
            var url = _isServiceVersion09OrNewer
                ? $"{_endpoint}/search"
                : $"{_endpoint}/search/{Uri.EscapeDataString(repositoryId.ToString())}";
            var request = new SearchRequestWireModel
            {
                RepositoryId = _isServiceVersion09OrNewer ? repositoryId.ToString() : null,
                Language = language.ToString(),
                Query = query
            };
            return await PostAsync<SearchRequestWireModel, SearchResponseWireModel>(url, request, repositoryId).ConfigureAwait(false);
        }

        /// <summary>
        /// Gets binary content stream
        /// </summary>
        public async Task<Stream> GetContentStreamAsync(OdmaId repositoryId, string contentId)
        {
            var encodedRepositoryId = Uri.EscapeDataString(repositoryId.ToString());
            var encodedContentId = Uri.EscapeDataString(contentId);
            var url = _isServiceVersion09OrNewer
                ? $"{_endpoint}/bin?repoId={encodedRepositoryId}&contentId={encodedContentId}"
                : $"{_endpoint}/bin/{encodedRepositoryId}/{encodedContentId}";

            if (_traceLevel > 0)
            {
                Console.WriteLine($">>>> {url}");
            }

            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            var response = await SendAsync(HttpMethod.Get, url).ConfigureAwait(false);
            stopwatch.Stop();

            if (_traceLevel > 1)
            {
                Console.WriteLine($"<<<< Duration: {stopwatch.ElapsedMilliseconds}ms");
            }

            try
            {
                await HandleErrorStatusCode(response, repositoryId,
                    notFoundMessage: $"Content stream not found in repository `{repositoryId}`").ConfigureAwait(false);
                return await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
            }
            catch
            {
                response.Dispose();
                throw;
            }
        }

        private static string AppendInclude(string url, string? include)
        {
            if (string.IsNullOrEmpty(include))
            {
                return url;
            }

            var separator = url.IndexOf('?') >= 0 ? '&' : '?';
            return $"{url}{separator}include={Uri.EscapeDataString(include!)}";
        }

        private async Task<T> GetAsync<T>(string url, OdmaId? repositoryId = null, OdmaId? objectId = null)
        {
            if (_traceLevel > 0)
            {
                Console.WriteLine($">>>> {url}");
            }

            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            using var response = await SendAsync(HttpMethod.Get, url).ConfigureAwait(false);
            stopwatch.Stop();

            if (_traceLevel > 1)
            {
                Console.WriteLine($"<<<< Duration: {stopwatch.ElapsedMilliseconds}ms");
            }

            await HandleErrorStatusCode(response, repositoryId, objectId).ConfigureAwait(false);

            var content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            
            if (_traceLevel > 2)
            {
                Console.WriteLine($"<<<< {content}");
            }

            var result = JsonSerializer.Deserialize<T>(content, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });

            if (result == null)
            {
                throw new OdmaServiceException("Failed to deserialize response");
            }

            return result;
        }

        private async Task<TResponse> PostAsync<TRequest, TResponse>(string url, TRequest request, OdmaId repositoryId)
        {
            if (_traceLevel > 0)
            {
                Console.WriteLine($">>>> POST {url}");
            }

            var json = JsonSerializer.Serialize(request);
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            using var response = await SendAsync(HttpMethod.Post, url, json).ConfigureAwait(false);
            stopwatch.Stop();

            if (_traceLevel > 1)
            {
                Console.WriteLine($"<<<< Duration: {stopwatch.ElapsedMilliseconds}ms");
            }

            await HandleErrorStatusCode(response, repositoryId, isSearchRequest: true).ConfigureAwait(false);

            var content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            
            if (_traceLevel > 2)
            {
                Console.WriteLine($"<<<< {content}");
            }

            var result = JsonSerializer.Deserialize<TResponse>(content, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });

            if (result == null)
            {
                throw new OdmaServiceException("Failed to deserialize response");
            }

            return result;
        }

        private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string? json = null)
        {
            var correlationHeader = AuditCorrelation.HeaderValue;
            var tokenProvider = _tokenProvider;
            var accessToken = tokenProvider == null
                ? _accessToken
                : await GetAccessTokenAsync(tokenProvider, forceRefresh: false).ConfigureAwait(false);
            using var request = CreateRequest(method, url, json, accessToken, correlationHeader);
            var originalUri = request.RequestUri;
            var response = await SendRequestAsync(request).ConfigureAwait(false);
            if (tokenProvider == null || response.StatusCode != HttpStatusCode.Unauthorized
                || Uri.Compare(originalUri, response.RequestMessage?.RequestUri, UriComponents.SchemeAndServer,
                    UriFormat.UriEscaped, StringComparison.OrdinalIgnoreCase) != 0
                || !response.Headers.WwwAuthenticate.Any(challenge =>
                    string.Equals(challenge.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase)))
            {
                return response;
            }

            response.Dispose();
            var refreshedToken = await GetAccessTokenAsync(tokenProvider, forceRefresh: true).ConfigureAwait(false);
            if (string.Equals(accessToken, refreshedToken, StringComparison.Ordinal))
            {
                throw new OdmaAuthenticationException("Authentication failed");
            }

            // The current POST operation is a read-only search. Re-create its body for the retry.
            using var retry = CreateRequest(method, url, json, refreshedToken, correlationHeader);
            return await SendRequestAsync(retry).ConfigureAwait(false);
        }

        private static HttpRequestMessage CreateRequest(HttpMethod method, string url, string? json, string? accessToken,
            string? correlationHeader)
        {
            var request = new HttpRequestMessage(method, url);
            if (json != null)
            {
                request.Content = new StringContent(json, Encoding.UTF8, "application/json");
            }
            if (accessToken != null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            }
            if (correlationHeader != null)
            {
                request.Headers.Add(AuditCorrelation.HeaderName, correlationHeader);
            }
            return request;
        }

        private static async Task<string> GetAccessTokenAsync(Func<bool, Task<string>> provider, bool forceRefresh)
        {
            string token;
            try
            {
                // IOdmaSession callers may be blocking on a thread with a synchronization context.
                token = await Task.Run(() => provider(forceRefresh)).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Provider messages may contain credentials.
                throw new OdmaAuthenticationException("The token provider could not supply an access token.");
            }

            if (!IsBearerCredential(token))
            {
                throw new OdmaAuthenticationException("The token provider returned an invalid access token.");
            }
            return token;
        }

        private static bool IsBearerCredential(string? token) => token != null && BearerCredential.IsMatch(token);

        private async Task<HttpResponseMessage> SendRequestAsync(HttpRequestMessage request)
        {
            try
            {
                // Buffer the response so interrupted downloads fail before handing a stream to the caller.
                return await _httpClient.SendAsync(request, HttpCompletionOption.ResponseContentRead).ConfigureAwait(false);
            }
            catch (Exception e) when (e is HttpRequestException || e is IOException || e is TaskCanceledException)
            {
                throw new OdmaServiceException($"HTTP request failed: {e.Message}", e);
            }
        }

        private async Task HandleErrorStatusCode(HttpResponseMessage response, OdmaId? repositoryId = null,
            OdmaId? objectId = null, bool isSearchRequest = false, string? notFoundMessage = null)
        {
            if (response.IsSuccessStatusCode)
            {
                return;
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                throw new OdmaAuthenticationException("Authentication failed");
            }

            var content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            var isProblem = string.Equals(response.Content.Headers.ContentType?.MediaType,
                "application/problem+json", StringComparison.OrdinalIgnoreCase);
            var (problemType, message) = isProblem ? ReadProblem(content) : (null, content);
            var status = (int)response.StatusCode;

            if (isSearchRequest && (status == 422
                || (status == 400 && !_isServiceVersion09OrNewer && !isProblem)))
            {
                if (message == null || message.Length == 0)
                {
                    message = "OpenDMA rejected the query expression or query language.";
                }
                throw new OdmaQuerySyntaxException(message);
            }

            switch (response.StatusCode)
            {
                case HttpStatusCode.Forbidden:
                    throw new OdmaAccessDeniedException($"Access denied: {message ?? response.ReasonPhrase}");

                case HttpStatusCode.NotFound:
                    if (repositoryId == null)
                    {
                        throw new OdmaException($"Resource not found: {message ?? response.ReasonPhrase}");
                    }
                    if (notFoundMessage != null)
                    {
                        throw new OdmaObjectNotFoundException(notFoundMessage, repositoryId, objectId!);
                    }
                    if (objectId != null)
                    {
                        throw new OdmaObjectNotFoundException(repositoryId, objectId);
                    }
                    throw new OdmaObjectNotFoundException(repositoryId);

                default:
                    var summary = problemType == null ? $"HTTP {status}" : $"HTTP {status} ({problemType})";
                    var detail = string.IsNullOrEmpty(message) ? response.ReasonPhrase : message;
                    throw new OdmaServiceException(string.IsNullOrEmpty(detail) ? summary : $"{summary}: {detail}");
            }
        }

        private static (string? Type, string? Message) ReadProblem(string content)
        {
            try
            {
                using var problem = JsonDocument.Parse(content);
                var root = problem.RootElement;
                if (root.ValueKind == JsonValueKind.Object)
                {
                    return (ReadProblemString(root, "type"),
                        ReadProblemString(root, "detail") ?? ReadProblemString(root, "title"));
                }
            }
            catch (JsonException)
            {
                // Keep the HTTP status when the server sends a malformed problem body.
            }
            return (null, null);
        }

        private static string? ReadProblemString(JsonElement problem, string name)
        {
            if (problem.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String)
            {
                var value = property.GetString();
                if (!string.IsNullOrWhiteSpace(value))
                {
                    return value;
                }
            }
            return null;
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                _httpClient?.Dispose();
                _disposed = true;
            }
        }
    }
}
