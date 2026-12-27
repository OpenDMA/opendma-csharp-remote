# OpenDMA REST client for C#

Please see [OpenDMA API for C#](https://github.com/OpenDMA/opendma-csharp-api)
for an introduction to OpenDMA and it's C# API.

Provides an OpenDMA Adaptor consuming the [OpenDMA REST API](https://github.com/OpenDMA/opendma-spec/blob/main/opendma-rest-api-spec.yaml).

## Installation

This library is available via [NuGet](https://nuget.org/). You can add OpenDMA.Remote to any .NET using...

#### ...the .NET CLI
```
dotnet add package OpenDMA.Remote
```

#### ...Visual Studio
1. Right-click your project → **Manage NuGet Packages...**
2. Search for **OpenDMA.Remote**
3. Click **Install**

## Usage

Use the `RemoteSessionFactory.Connect` method to establish an `IOdmaSession`
with a REST-ful OpenDMA service. Use HTTPS in production when sending
credentials. The client also accepts HTTP for local development and testing.

```csharp
using OpenDMA.Api;
using OpenDMA.Remote;

var session = RemoteSessionFactory.Connect(
    endpoint: "https://ecm.example.com/opendma",
    username: "user",
    password: "secret");
```

To use an OAuth 2.0 access token intended for the OpenDMA API, call
```csharp
var session = RemoteSessionFactory.ConnectWithAccessToken("https://ecm.example.com/opendma", accessToken);
```

For a long-lived session, supply an async token provider.
```csharp
var session = RemoteSessionFactory.ConnectWithTokenProvider(
    "https://ecm.example.com/opendma", getTokenAsync);
```

The provider is a `Func<bool, Task<string>>` invoked on a thread pool thread.
With `false`, it can return a cached token or renew one that is about to expire.
If the service responds with `401` and a Bearer challenge, the client calls
the provider with `true` and retries once when the provider supplies a different
token. The application handles OAuth sign-in and renewal. For a fixed token,
connect again with the replacement token when it expires.

### Audit correlation ID

Use `AuditCorrelation.BeginScope()` to attach your application's existing
activity ID, such as a chat ID, to OpenDMA requests made inside the block.

```csharp
using (AuditCorrelation.BeginScope("chat/Demo/42"))
{
    var results = session.Search(repositoryId, queryLanguage, query);
    foreach (var obj in results.GetObjects())
    {
        Console.WriteLine(obj.Id);
    }
}
```

The client sends a valid ID verbatim as an unquoted `X-Correlation-ID` header
value. The ID must be non-empty and contain only visible ASCII characters and
optional internal spaces. Invalid values, including IDs with carriage returns
or line feeds, raise `ArgumentException` before a request is sent.

Keep the scope open while consuming
results or reading content so lazy lookups and download requests carry the
same ID. Wrap the call to `Connect` in the scope if discovery should also
carry it. Nested scopes restore the previous ID on exit. Requests outside a
scope omit the header.

## Example

Run the tutorial REST service docker container:
```
docker run -p 8080:8080 ghcr.io/opendma/tutorial-xmlrepo:0.8
```

It will provide the tutorial xml repository. Make sure that this service is available
by opening  
http://localhost:8080/opendma  
in a web browser.

<details>
  <summary>Troubleshooting</summary>
  
  If the GitHub Container Registry (ghcr.io) is blocked in your environment, you can use our mirror on Docker Hub:
  ```
  docker run -p 8080:8080 opendma/tutorial-xmlrepo:latest
  ```

  If the local port 8080 is already in use, you can map to a different port, e.g. 8090:
  ```
  docker run -p 8090:8080 ghcr.io/opendma/tutorial-xmlrepo:latest
  ```

  To run in deamon mode in the background:
  ```
  docker run -d --name opendma-tutorial-xmlrepo -p 8080:8080 ghcr.io/opendma/tutorial-xmlrepo:latest
  ```

</details>

Check out this repository, open the `OpenDMA.Remote.Example` project and run `OpenDMAExample`.