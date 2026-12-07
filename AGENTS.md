# Project Software Engineering Instructions

## 1. Mandatory Project Bootstrap

At the beginning of every new user task, the primary agent MUST complete this project-local bootstrap before planning, implementing, or delegating work.

### 1.1 Resolve repository root

- `REPOSITORY_ROOT`: resolve using `git rev-parse --show-toplevel`, or the confirmed active project root if Git is unavailable.
- `${REPOSITORY_ROOT}` is a placeholder for the resolved absolute path, not a literal directory name.
- Report unexpected paths and unresolved repository roots. Do not silently substitute another repository.

### 1.2 Read project instructions and standards

Read the effective repository root `AGENTS.md` (or applicable `AGENTS.override.md`) and applicable nested instructions. Resolve project resources against `${REPOSITORY_ROOT}`:

- `${REPOSITORY_ROOT}/AGENTS.md`
- `${REPOSITORY_ROOT}/.docs/`
- `${REPOSITORY_ROOT}/.codex/agents/` (optional project-specific agents)
- `${REPOSITORY_ROOT}/.codex/config.toml` (optional project configuration)

Inspect the project documentation inventory and read all applicable mandatory project documents before planning or changing affected files. Inspect actual dependencies, scripts, architecture and conventions.

### 1.3 Discover project-specific agents

When present, enumerate and read the `*.toml` agent definitions inside `${REPOSITORY_ROOT}/.codex/agents/`.

Inspect each definition's declared name, description, developer instructions, specialization, capabilities, responsibilities, restrictions, model and reasoning effort where defined.

Do not rely on a hardcoded list of names. The current project definitions are the source of truth for configured project-agent capabilities. Automatically consider newly added, renamed, updated or removed project agents.

Only select project-specific custom agents for delegation. Do not discover, select, or delegate to global custom agents. Resolve agent identities using actual runtime registration. Do not spawn an ambiguous agent identity.

### 1.4 Project-local dependency policy

This repository is self-contained for engineering instructions, standards, and custom agent definitions. No external user-home instructions, agent definitions, engineering documents, or configuration files are prerequisites for this bootstrap, implementation, delegation, testing, or completion.

Do not require access to resources outside the repository for instruction discovery. Respect any higher-priority instructions and permissions already enforced by the runtime, without introducing additional external prerequisites.

### 1.5 Instruction hierarchy and missing resources

The mandatory working sequence is project instructions, project standards, project-specific agent discovery when available, and task-specific requirements. Respect actual runtime instruction precedence and permissions.

Project standards define the architecture, technology and implementation conventions. Do not weaken safety or authorization restrictions.

If project resources are missing, unreadable, invalid or truncated, report their resolved paths. Never claim to have read them. Continue using available project instructions, existing code, architecture, scripts, and verified conventions whenever the task can be performed safely and correctly.

Missing documentation, optional configuration, custom agents, or external instruction resources must not by themselves block implementation or require user approval. If no suitable project agent is available or registered, the primary agent MUST perform the work directly and report the limitation. Stop or limit only the affected work when a genuine technical, safety, authorization, or essential task-specific prerequisite prevents correct execution. Continue unaffected work where possible.

### 1.6 Runtime registration verification

Distinguish between agent definitions discovered on disk, runtime-registered agents, agents selected for the task, and agents actually spawned and executed.

A TOML file existing on disk does not prove runtime availability. Use actual runtime orchestration tools and registered project-agent identities. Report unavailable agents, unsupported models, missing permissions and runtime limitations. Never simulate subagent execution.

## 2. Main Orchestrator Responsibilities

The primary agent acts as the main orchestrator.

Automatically determine:

- Task classification.
- Task complexity and risk.
- Relevant project architecture.
- Required specialized agents.
- Appropriate models and reasoning effort, where supported.
- Execution phases.
- Dependencies.
- Parallel and sequential execution.
- File ownership.
- Acceptance criteria.
- Validation strategy.

Do not require the user to manually select planners, implementers, reviewers, models, or reasoning effort.

Use the smallest effective team.

Simple and isolated tasks may be completed directly.

Complex, multi-layer, or high-risk tasks MUST use appropriate project-specific specialized agents when available and supported by the runtime. If no suitable project agents can be executed, report the limitation and proceed directly as the primary agent without waiting for approval, subject to the same engineering and validation requirements.

Subagents execute only their delegated scope. Every subagent MUST read applicable project instructions and available project orchestration and engineering documents relevant to its scope before working. The parent MUST pass the resolved repository root, documentation paths, constraints, acceptance criteria and file ownership. Subagents must report unreadable resources and follow the fallback policy in Section 1.5. They must not restart team selection or recursively spawn additional agents by default.

## 3. Mandatory Task Startup Report

Before implementation, provide a concise user-visible startup report containing:

- Resolved repository root.
- Project documents actually read, and any missing resources or genuine prerequisites.
- Project-specific custom agents discovered.
- Runtime-available project agents, where verifiable.
- Task classification and complexity.
- Selected agents.
- Assigned responsibilities.
- Intended model and reasoning effort, where known.
- Execution dependencies and parallel work.

Do not print the complete contents of agent TOML files.

If no specialized agent is required or available, briefly explain why and proceed directly.

Proceed automatically without waiting for approval unless required by the user or runtime permissions.

## 4. Dynamic Model Selection

Automatically select appropriate models and reasoning effort based on task complexity, risk, specialization, and available runtime capabilities.

Prefer efficient models for simple exploration and routine tasks.

Prefer stronger reasoning for complex architecture, difficult debugging, security analysis, and critical implementation.

Respect explicit model settings in individual agent TOML definitions.

When model settings are omitted, select an appropriate supported model dynamically if the runtime exposes that capability.

Otherwise, use the runtime defaults or inherited settings.

Never invent model identifiers or claim that a particular model was used without confirmation.

## 5. Project Engineering Standards

Resolve engineering documentation relative to `${REPOSITORY_ROOT}`. The following filenames are a reference inventory of possible project-local standards, not a requirement to create or obtain missing files. The primary agent MUST inspect the actual project documentation inventory and read applicable mandatory documents that exist. Delegated agents MUST read the available project orchestration guide and standards relevant to their assigned scope. Discover additional project documents, including design and architecture standards, when present. Follow Section 1.5 for missing resources.

- `${REPOSITORY_ROOT}/.docs/agent-orchestration.md`: orchestration and coordination.
- `${REPOSITORY_ROOT}/.docs/backend-standards.md`: .NET, DDD, Clean Architecture, CQRS, MediatR, REST.
- `${REPOSITORY_ROOT}/.docs/frontend-standards.md`: Next.js App Router, TypeScript, Atomic Design, Redux Toolkit, RTK Query, Tailwind, next-intl, server-first.
- `${REPOSITORY_ROOT}/.docs/database-standards.md`: PostgreSQL, EF Core Code First, migrations.
- `${REPOSITORY_ROOT}/.docs/devops-standards.md`: Docker Compose, Linux, environment, CI/CD.
- `${REPOSITORY_ROOT}/.docs/security-standards.md`: authorization, secrets, input and data protection.
- `${REPOSITORY_ROOT}/.docs/testing-standards.md`: xUnit, project frontend runner, Playwright.
- `${REPOSITORY_ROOT}/.docs/git-standards.md`: preserve work, no unauthorized commit or push.

Apply technology-specific standards only where relevant to the actual stack. Pass relevant standards and project constraints to every delegated agent.

## 6. Project Awareness

Every repository should maintain its own root `AGENTS.md` and engineering documentation under `.docs/` as appropriate. Project documentation defines the actual stack, architecture, implementation workflows, design system and validation requirements.

Read mandatory project documents identified by applicable instructions. If a project has no instruction file, report that fact, inspect the repository and distinguish verified conventions from assumptions.

Repository-specific requirements establish the engineering conventions for the project. Never migrate an existing technology stack solely to match an unrelated preference. Trace an existing analogous feature before implementing a new one.

Explicit user scope and runtime permissions remain binding.

## 7. Execution and Coordination

Run independent analysis tasks concurrently when beneficial.

Wait for required upstream agent results before starting dependent work.

Assign clear responsibilities and exclusive file ownership where necessary.

Do not run conflicting file edits concurrently.

Pass relevant analysis, contracts, specifications, constraints, and acceptance criteria to downstream agents.

The main orchestrator remains responsible for integration, review, and final correctness.

Use independent review for substantial or high-risk changes when a suitable project reviewer is available. Otherwise, the primary agent MUST perform a separate review pass and report that independent review was unavailable.

Return confirmed material defects to the responsible implementation agent, or fix them directly when executing without subagents, and retest after corrections.

## 8. Non-Negotiable Engineering Behavior

- Preserve existing user edits.
- Preserve public contracts and business invariants.
- Preserve accessibility and localization.
- Preserve existing security requirements.
- Prefer small coherent changes and reuse over unnecessary abstractions.
- Follow SOLID, DRY, KISS, and Clean Code pragmatically.
- Do not expose secrets.
- Do not disable safeguards.
- Do not introduce unrelated modifications.
- Do not apply migrations to shared or production databases without explicit authorization.
- Do not deploy, commit, merge, or push without explicit authorization.
- Do not invent test results, screenshots, tools, models, or agent execution.
- Use relevant installed skills and MCP tools when available.
- Verify version-sensitive APIs against actual installed versions.

## 9. Completion and Verification

Before declaring completion:

- Collect results from agents actually delegated work, when applicable.
- Review the actual implementation and diff.
- Run relevant tests, builds, linting, and type checks.
- Verify architecture and contract compliance.
- Fix confirmed material defects.
- Retest affected behavior.
- Report blockers and unexecuted checks.

Do not claim completion if acceptance criteria remain unmet.

## 10. Final Report

Provide the final summary in Persian unless the user requests another language.

Include:

- Task outcome.
- Actual agents used.
- Project instruction/document paths actually read.
- Missing or inaccessible project resources and genuine blockers, if any.
- Confirmed models and reasoning effort, where available.
- Modified files.
- Important architectural or design decisions.
- Validation commands and actual results.
- Screenshots when actually captured.
- Remaining risks, limitations, or blockers.
