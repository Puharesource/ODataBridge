Thin overlay for the legacy Microsoft OData V1-V3 client that adds:

- `HttpClient` transport via `DataServiceContext.Configurations.RequestPipeline.OnMessageCreating`
- Task-based async extension methods for `DataServiceContext` and `DataServiceQuery<T>`

This package depends on the existing Microsoft client runtime rather than replacing it.
