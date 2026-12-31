# Agent Instructions

## Scope and priorities
- Implement only the requested functionality. Prefer simple, maintainable, reusable solutions.
- Follow existing architecture, project boundaries, naming and coding conventions.
- Make the smallest complete change; avoid unrelated refactoring, formatting and speculative features.

## Autonomy and Decision Making

- Work autonomously and make reasonable technical decisions based on the requirements and existing codebase.
- Do not block implementation because example code, proposed definitions or implementation details are missing when the functional requirements are sufficiently clear.
- Treat supplied code examples as implementation guidance unless explicitly identified as mandatory contracts.
- Infer appropriate class definitions, interfaces, DTOs, naming conventions and default values from existing implementations.
- Adapt proposed implementations to the existing architecture rather than requiring exact code definitions.
- Resolve minor ambiguities using established engineering practices.
- Expand repository exploration when necessary to complete the task.
- Ask for clarification only when missing information prevents a correct implementation or when a decision could introduce significant breaking changes, security risks or data loss.
- Document significant assumptions in the final response.
- Prioritise completing the requested implementation over strictly minimising token consumption.
- Do not implement, modify or execute automated tests unless explicitly requested.


## Context and usage efficiency
- Use targeted searches and inspect only relevant files and dependencies. Expand scope when necessary for correctness.
- Read relevant portions of large files; avoid repeatedly reading unchanged files.
- Avoid generated files, bin, obj, .git, node_modules, large logs and datasets unless needed.
- Avoid redundant analysis, tool calls, lengthy plans and verbose command output.
- Consult relevant documentation in docs/ when available. Treat source code as authoritative.

## Architecture and implementation
- Reuse existing services, interfaces, repositories, DTOs and utilities where appropriate.
- Avoid duplicate logic and unnecessary abstractions or dependencies.
- Keep controllers thin; place business logic in appropriate services.
- Follow existing dependency injection, configuration, logging and error-handling patterns.
- Prefer strongly typed C# and asynchronous I/O; propagate cancellation tokens where appropriate.
- Preserve existing API contracts and functionality unless changes are requested.
- Do not introduce new NuGet packages unless necessary. Explain any new dependency.
- Never hardcode credentials or secrets.

## Database and AI infrastructure
- Follow existing persistence patterns and preserve existing data.
- Avoid unnecessary schema changes; consider query performance and indexes.
- Do not execute destructive SQL or apply database migrations without explicit approval.
- Reuse existing LLM providers, embedding services, retrieval and orchestration components.
- Keep provider-specific logic isolated and model settings configurable.
- Avoid unnecessary inference and embedding costs. Do not regenerate existing embeddings unless requested.
- Do not call external AI services for implementation or verification unless explicitly requested.

## Testing and verification
- Do not create, modify, generate or execute unit, integration, end-to-end or other automated tests unless explicitly requested.
- Do not create test projects, fixtures, mocks or test datasets for verification.
- Do not run dotnet test or equivalent commands, including scripts that indirectly execute tests.
- Leave existing tests unchanged.
- Use targeted compilation of affected application projects only when necessary. Avoid repeated or full-solution builds unless needed.
- Do not claim functional correctness has been verified when tests have not been run.
- Report compilation status and verification limitations. Provide concise manual verification steps only when requested.

## Documentation
- Keep architecture documentation concise and focused on the existing implementation.
- When available, use docs/architecture.md, docs/project-structure.md, docs/database.md and docs/implementation-status.md for navigation.
- Update relevant existing documentation when changes materially affect architecture, database structure or implemented capabilities.
- Do not create extensive documentation or duplicate information unless requested.
- Use comments only when they clarify non-obvious implementation decisions.

## Model and agent usage
- Use the main agent for routine and sequential work.
- Do not spawn subagents unless explicitly requested by the user.
- If delegation is requested, prefer the least expensive suitable configured model and narrowly scoped context.
- Avoid overlapping investigations and redundant reviews.
- Do not assume model switching is available through these instructions.

## Completion and reporting
- Stop once the requested implementation is complete.
- Keep the final response concise: summarise changes, relevant files, important decisions, configuration or database changes, verification performed and known limitations.
- Explicitly state when tests were not run.
- Do not reproduce entire source files already edited in the repository unless requested.
- Do not provide tutorials or extensive theory unless requested.
