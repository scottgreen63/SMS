specification {
  element actor
  element system
  element container
  element component
  element external_system
}

model {
  sms_user = actor 'SMS User' {
	description 'Uses the SMS3 web application for safety workflows.'
  }

	flypdx_website = actor 'FlyPDX Website' {
	description 'External website client that submits and queries hazard reports through SMS3 API endpoints.'
  }

  sql_database = external_system 'SMS SQL Database' {
	description 'Primary relational data store.'
  }

  hazard_storage = external_system 'Hazard Evidence File Cloud Storage' {
	description 'Cloud object storage for uploaded hazard evidence files.'
  }
  email_notification = external_system 'Email Notification Service' {
	description 'Email Notifications for mitigation approval requests, report inaction, and others '
  }
  pdxsms = system 'PDXSMS_V2' {
	description 'Safety Management System solution.'

	presentation = container 'Presentation (SMS3)' {
	  description 'Blazor UI, API endpoints, hubs, middleware, and auth/session orchestration.'

	  ui_components = component 'Blazor Components and Pages' {
		description 'Razor pages/components for listings, workflows, dialogs, and navigation.'
	  }

	  api_layer = component 'API Endpoints, Models, and Services' {
		description 'External API contracts, endpoint handlers, and request-processing services.'
	  }

	  ui_event_handlers = component 'UI Event Handlers' {
		description 'EventBus UI handlers and notification dispatch integration.'
	  }

	  live_update_hubs = component 'Live Update Hubs' {
		description 'SignalR live updates and lock/update broadcast plumbing.'
	  }

	  middleware_security = component 'Middleware and Security' {
		description 'Request pipeline, auth/session middleware, and security helpers.'
	  }

	  startup_configuration = component 'Program and DI Configuration' {
		description 'Startup wiring, dependency registration, and app configuration.'
	  }

	  ui_components -> api_layer 'Calls internal API services'
	  ui_event_handlers -> live_update_hubs 'Dispatches UI event notifications'
	  startup_configuration -> ui_components 'Registers'
	  startup_configuration -> api_layer 'Registers'
	  startup_configuration -> ui_event_handlers 'Registers'
	  startup_configuration -> live_update_hubs 'Registers'
	  startup_configuration -> middleware_security 'Configures pipeline'
	}

	application = container 'Application' {
	  description 'Use-case orchestration and CQRS execution.'

	  cqrs = component 'CQRS' {
		description 'Commands, queries, handlers, and request pipeline behaviors.'
	  }

	  application_services = component 'Application Services' {
		description 'Use-case orchestration services and coordinators.'
	  }

	  event_bus_services = component 'EventBus Services' {
		description 'Domain/integration/UI event publish-subscribe orchestration.'
	  }

	  application_interfaces = component 'Application Interfaces' {
		description 'Abstractions consumed by Presentation and Infrastructure.'
	  }

	  application_configuration = component 'Application Configuration' {
		description 'Dependency registration and extension wiring.'
	  }

	  cqrs -> application_services 'Coordinates use-case execution'
	  cqrs -> event_bus_services 'Publishes and consumes events'
	  api_layer -> cqrs 'Dispatches commands/queries via mediator'
	  application_services -> application_interfaces 'Depends on abstractions'
	  application_configuration -> cqrs 'Registers'
	  application_configuration -> application_services 'Registers'
	  application_configuration -> event_bus_services 'Registers'
	}

	domain = container 'Domain' {
	  description 'Core business model and rules.'

	  entities = component 'Entities' {
		description 'Aggregate roots and domain entities for SMS workflows.'
	  }

	  value_objects = component 'Value Objects' {
		description 'Typed identifiers and immutable value concepts.'
	  }

	  smart_enums = component 'Enums and SmartEnums' {
		description 'Statuses, types, and constrained value sets.'
	  }

	  domain_events = component 'Event Contracts' {
		description 'Domain/integration/UI event contract definitions.'
	  }

	  domain_errors = component 'Domain Errors' {
		description 'Standardized domain error contracts.'
	  }

	  domain_services = component 'Domain Services' {
		description 'Domain behavior not owned by a single entity.'
	  }

	  entities -> value_objects 'Composes'
	  entities -> smart_enums 'Uses'
	  domain_services -> entities 'Operates on'
	  domain_services -> domain_errors 'Returns/uses'
	}

	infrastructure = container 'Infrastructure' {
	  description 'Persistence and external integration implementations.'

	  infrastructure_interfaces = component 'Infrastructure Interfaces' {
		description 'Contracts consumed by Application services and fulfilled by Infrastructure implementations.'
	  }

	  persistence_repositories = component 'Persistence Repositories' {
		description 'Repository implementations and stored-procedure execution paths.'
	  }

	  persistence_services = component 'Persistence Services' {
		description 'Persistence-oriented services coordinating repository calls and transaction-safe data operations.'
	  }

	  data_access_gateways = component 'DataAccess Gateways' {
		description 'Database command execution helpers and stored-procedure invocation plumbing.'
	  }

	  data_access_sql_contracts = component 'DataAccess SQL Contracts' {
		description 'Procedure names, parameter names, and field-name constants used by persistence layer.'
	  }

	  data_access_mappers = component 'DataAccess and Mappers' {
		description 'Reader-to-domain mapping functions and value conversion logic.'
	  }

	  integration_services = component 'Integration Services' {
		description 'Cloud file storage, email, queue, and external connectors.'
	  }

	  security_services = component 'Security' {
		description 'Authentication and security infrastructure implementations.'
	  }

	  infrastructure_configuration = component 'Infrastructure Configuration' {
		description 'Dependency registration for infrastructure layer.'
	  }

	  infrastructure_common = component 'Infrastructure Common' {
		description 'Cross-cutting infrastructure helpers and constants.'
	  }

	  infrastructure_configuration -> infrastructure_interfaces 'Registers interface -> implementation bindings'
	  application_services -> infrastructure_interfaces 'Calls abstractions via DI'

	  infrastructure_interfaces -> persistence_repositories 'Implemented by'
	  infrastructure_interfaces -> persistence_services 'Implemented by'
	  infrastructure_interfaces -> integration_services 'Implemented by'
	  infrastructure_interfaces -> security_services 'Implemented by'

	  persistence_services -> persistence_repositories 'Coordinates repository operations'
	  persistence_repositories -> data_access_gateways 'Executes procedures and commands'
	  data_access_gateways -> data_access_sql_contracts 'Uses procedure/parameter/field contracts'
	  data_access_gateways -> data_access_mappers 'Uses mapper functions'
	  data_access_mappers -> shared 'Uses shared conversion/common helpers'

	  infrastructure_configuration -> persistence_repositories 'Registers'
	  infrastructure_configuration -> persistence_services 'Registers'
	  infrastructure_configuration -> data_access_gateways 'Registers'
	  infrastructure_configuration -> integration_services 'Registers'
	  infrastructure_configuration -> security_services 'Registers'
	  infrastructure_configuration -> infrastructure_common 'Registers'

	  persistence_repositories -> sql_database 'Reads/Writes'
	  persistence_services -> sql_database 'Coordinates writes/reads through repositories'
	  data_access_gateways -> sql_database 'Executes stored procedures'
	  integration_services -> hazard_storage 'Uploads/Resolves files'
	  integration_services -> email_notification 'Sends to AWS SMTP Service'
	}

	shared = container 'Shared' {
	  description 'Cross-cutting common and configuration artifacts.'

	  shared_common = component 'Common' {
		description 'Result models, utility helpers, constants, and shared primitives.'
	  }

	  shared_configuration = component 'Configuration' {
		description 'Shared configuration objects/options used across layers.'
	  }

	  shared_data_assets = component 'Data and Import Assets' {
		description 'Reference CSV/XLSX and import helper artifacts.'
	  }

	  shared_configuration -> shared_common 'Builds on common primitives'
	  shared_data_assets -> shared_common 'Uses shared helpers'
	}

	presentation -> application 'Sends CQRS commands/queries'
	presentation -> domain 'Uses domain types for UI/API contracts'
	presentation -> infrastructure 'Uses infrastructure services'
	presentation -> shared 'Uses shared primitives/configuration'

	application -> domain 'Uses domain model'
	application -> infrastructure 'Uses persistence/integration implementations'
	application -> shared 'Uses shared primitives'

	domain -> shared 'Uses shared primitives'

	infrastructure -> domain 'Maps and persists domain entities'
	infrastructure -> shared 'Uses shared primitives/configuration'
  }

  sms_user -> pdxsms.presentation 'Uses web UI'
	flypdx_website -> api_layer 'Submits reports and queries status via API'
}

views {
  view index {
	title 'PDXSMS_V2 - Landscape'
	include *
  }

  view of pdxsms {
	title 'PDXSMS_V2 - Container Overview'
	include *
  }

  view of pdxsms.presentation {
	title 'Presentation - Components'
	include *
  }

  view of pdxsms.application {
	title 'Application - Components'
	include *
  }

  view of pdxsms.domain {
	title 'Domain - Components'
	include *
  }

  view of pdxsms.infrastructure {
	title 'Infrastructure - Components (Detailed)'
	include *
  }

  view of pdxsms.shared {
	title 'Shared - Components'
	include *
  }
}
