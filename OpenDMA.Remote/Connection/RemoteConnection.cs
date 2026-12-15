using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using OpenDMA.Api;

namespace OpenDMA.Remote.Connection
{
    /// <summary>
    /// Manages HTTP communication with the OpenDMA REST service
    /// </summary>
    public class RemoteConnection : IDisposable
    {
        private readonly HttpClient _httpClient;
        private readonly string _endpoint;
        private readonly int _traceLevel;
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
        {
            _endpoint = endpoint.TrimEnd('/');
            _traceLevel = traceLevel;
            _httpClient = new HttpClient();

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
            return await GetAsync<ServiceDescriptorWireModel>(url, null, null);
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
            return await GetAsync<ObjectWireModel>(AppendInclude(url, include), repositoryId, null);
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
            return await GetAsync<ObjectWireModel>(AppendInclude(url, include), repositoryId, objectId);
        }

        internal async Task<ObjectWireModel> GetObjectByPathAsync(
            OdmaId repositoryId, string path, string? include)
        {
            var encodedRepositoryId = Uri.EscapeDataString(repositoryId.ToString());
            var encodedPath = Uri.EscapeDataString(path);
            var url = $"{_endpoint}/obj-by-path?repoId={encodedRepositoryId}&path={encodedPath}";

            try
            {
                return await GetAsync<ObjectWireModel>(AppendInclude(url, include), repositoryId);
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
                return await GetAsync<ObjectWireModel>(url, repositoryId);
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
            return await PostAsync<SearchRequestWireModel, SearchResponseWireModel>(url, request, repositoryId, true);
        }

        /// <summary>
        /// Gets binary content stream
        /// </summary>
        public async Task<Stream> GetContentStreamAsync(OdmaId repositoryId, string contentId)
        {
            var url = $"{_endpoint}/bin/{Uri.EscapeDataString(repositoryId.ToString())}/{Uri.EscapeDataString(contentId)}";
            
            if (_traceLevel > 0)
            {
                Console.WriteLine($">>>> {url}");
            }

            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            var response = await _httpClient.GetAsync(url);
            stopwatch.Stop();

            if (_traceLevel > 1)
            {
                Console.WriteLine($"<<<< Duration: {stopwatch.ElapsedMilliseconds}ms");
            }

            await HandleErrorStatusCode(response, repositoryId, null);
            return await response.Content.ReadAsStreamAsync();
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
            var response = await _httpClient.GetAsync(url);
            stopwatch.Stop();

            if (_traceLevel > 1)
            {
                Console.WriteLine($"<<<< Duration: {stopwatch.ElapsedMilliseconds}ms");
            }

            await HandleErrorStatusCode(response, repositoryId, objectId);

            var content = await response.Content.ReadAsStringAsync();
            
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

        private async Task<TResponse> PostAsync<TRequest, TResponse>(string url, TRequest request, OdmaId? repositoryId = null, bool isSearchRequest = false)
        {
            if (_traceLevel > 0)
            {
                Console.WriteLine($">>>> POST {url}");
            }

            var json = JsonSerializer.Serialize(request);
            var httpContent = new StringContent(json, Encoding.UTF8, "application/json");

            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            var response = await _httpClient.PostAsync(url, httpContent);
            stopwatch.Stop();

            if (_traceLevel > 1)
            {
                Console.WriteLine($"<<<< Duration: {stopwatch.ElapsedMilliseconds}ms");
            }

            await HandleErrorStatusCode(response, repositoryId, null, isSearchRequest);

            var content = await response.Content.ReadAsStringAsync();
            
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

        private static async Task HandleErrorStatusCode(HttpResponseMessage response, OdmaId? repositoryId = null, OdmaId? objectId = null, bool isSearchRequest = false)
        {
            if (response.IsSuccessStatusCode)
            {
                return;
            }

            var content = await response.Content.ReadAsStringAsync();

            switch (response.StatusCode)
            {
                case HttpStatusCode.Unauthorized:
                    throw new OdmaAuthenticationException("Authentication failed");
                
                case HttpStatusCode.Forbidden:
                    throw new OdmaAccessDeniedException($"Access denied: {content}");
                
                case HttpStatusCode.NotFound:
                    if (repositoryId != null && objectId != null)
                    {
                        throw new OdmaObjectNotFoundException(repositoryId, objectId);
                    }
                    else if (repositoryId != null)
                    {
                        throw new OdmaObjectNotFoundException(repositoryId);
                    }
                    else
                    {
                        throw new OdmaException($"Resource not found: {content}");
                    }
                
                case HttpStatusCode.BadRequest:
                    if (isSearchRequest)
                    {
                        throw new OdmaQuerySyntaxException($"Invalid query syntax: {content}");
                    }
                    else
                    {
                        throw new OdmaServiceException($"Bad request: {content}");
                    }
                
                default:
                    throw new OdmaServiceException($"HTTP {(int)response.StatusCode}: {content}");
            }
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
