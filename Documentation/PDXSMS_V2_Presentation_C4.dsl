	specification {
	  element actor
	  element system
	  element container
	  element component
	}

	model {
	  sms_user = actor 'SMS User' {
	    description 'Uses the SMS3 web application.'
	  }

	  api_client = actor 'External API Client' {
	    description 'Uses confidential hazard reporting API endpoints.'
	  }

	  pdxsms = system 'PDXSMS_V2' {
	    presentation = container 'Presentation (SMS3)' {
	      description 'Blazor UI, API surface, event handlers, hubs, middleware, and session/auth orchestration.'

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
	      ui_event_handlers -> live_update_hubs 'Dispatches notification updates'
	      startup_configuration -> ui_components 'Registers'
	      startup_configuration -> api_layer 'Registers'
	      startup_configuration -> ui_event_handlers 'Registers'
	      startup_configuration -> live_update_hubs 'Registers'
	      startup_configuration -> middleware_security 'Configures pipeline'
	    }

	    application = container 'Application'
	    domain = container 'Domain'
	    infrastructure = container 'Infrastructure'
	    shared = container 'Shared'

	    presentation -> application 'Sends CQRS commands/queries'
	    presentation -> domain 'Uses domain types for UI and API contracts'
	    presentation -> infrastructure 'Uses infrastructure services'
	    presentation -> shared 'Uses shared primitives/configuration'
	  }

	  sms_user -> pdxsms.presentation 'Uses web UI'
	  api_client -> pdxsms.presentation 'Calls API endpoints'
	}

	views {
	  view index {
	    title 'Presentation - Context'
	    include *
	  }

	  view of presentation {
	    title 'Presentation - Components'
	    include *
	  }
	}
