Thin overlay for the legacy Microsoft OData V1-V3 client that adds:

- `HttpClient` transport via `DataServiceContext.Configurations.RequestPipeline.OnMessageCreating`
- NTLM-aware `HttpClientHandler` and `HttpClient` helper factories
- Task-based async extension methods for `DataServiceContext` and `DataServiceQuery<T>`

This package depends on the existing Microsoft client runtime rather than replacing it.

The package also ships a `buildTransitive` props file that enables managed NTLM automatically for consuming projects on non-Windows machines.
