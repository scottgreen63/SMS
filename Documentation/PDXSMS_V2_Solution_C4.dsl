	specification {
	  element actor
	  element system
	  element container
	  element external_system
	}

	model {
	  sms_user = actor 'SMS User' {
	    description 'Uses SMS3 UI for hazard and safety workflows.'
	  }

	  api_client = actor 'External API Client' {
	    description 'Submits Hazard Reports and queries Hazard Report status through API endpoints.'
	  }

	  sql_database = external_system 'SMS SQL Database' {
	    description 'Primary relational data store.'
	  }

	  hazard_storage = external_system 'Hazard File Cloud Storage' {
	    description 'Cloud storage for uploaded hazard files.'
	  }

	  pdxsms = system 'PDXSMS_V2' {
	    description 'Safety Management System solution.'

	    presentation = container 'Presentation (SMS3)' {
	      description 'Blazor Server UI, API endpoints, hubs, middleware, and auth/session flows.'
	    }

	    application = container 'Application' {
	      description 'CQRS handlers, orchestration services, and event-bus workflow orchestration.'
	    }

	    domain = container 'Domain' {
	      description 'Entities, value objects, smart enums, events, and domain rules.'
	    }

	    infrastructure = container 'Infrastructure' {
	      description 'Persistence, repositories, mappers, integrations, and security implementations.'
	    }

	    shared = container 'Shared' {
	      description 'Cross-cutting common and configuration primitives.'
	    }

	    presentation -> application 'Invokes commands and queries'
	    presentation -> domain 'Uses domain types for rendering and decisions'
	    presentation -> infrastructure 'Uses infrastructure services via DI'
	    presentation -> shared 'Uses shared config/common utilities'

	    application -> domain 'Implements business use cases'
	    application -> infrastructure 'Uses repository/integration implementations'
	    application -> shared 'Uses shared primitives'

	    domain -> shared 'Uses shared primitives'

	    infrastructure -> domain 'Maps and persists domain entities'
	    infrastructure -> shared 'Uses shared configuration/common primitives'
	    infrastructure -> sql_database 'Reads/Writes'
	    infrastructure -> hazard_storage 'Uploads/Resolves hazard files'
	  }

	  sms_user -> pdxsms.presentation 'Uses web UI'
	  api_client -> pdxsms.presentation 'Calls HTTP API'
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
	}
