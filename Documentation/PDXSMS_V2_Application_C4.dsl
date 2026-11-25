	specification {
	  element system
	  element container
	  element component
	}

	model {
	  pdxsms = system 'PDXSMS_V2' {
	    presentation = container 'Presentation (SMS3)'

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
	      application_services -> application_interfaces 'Depends on abstractions'
	      application_configuration -> cqrs 'Registers'
	      application_configuration -> application_services 'Registers'
	      application_configuration -> event_bus_services 'Registers'
	    }

	    domain = container 'Domain'

		infrastructure = container 'Infrastructure' {
		  infrastructure_interfaces = component 'Infrastructure Interfaces' {
			description 'Contracts consumed by Application services and fulfilled by Infrastructure implementations.'
		  }

		  persistence_repositories = component 'Persistence Repositories' {
			description 'Repository implementations behind infrastructure contracts.'
		  }

		  integration_services = component 'Integration Services' {
			description 'Cloud storage/email/queue and external integration services behind infrastructure contracts.'
		  }
		}
	    shared = container 'Shared'

	    presentation -> application 'Sends commands/queries'
	    application -> domain 'Uses domain model'
	    application -> infrastructure 'Uses persistence/integration implementations'
	    application -> shared 'Uses shared primitives'

		application_services -> infrastructure_interfaces 'Calls abstractions via DI'
		infrastructure_interfaces -> persistence_repositories 'Implemented by'
		infrastructure_interfaces -> integration_services 'Implemented by'
	  }
	}

	views {
	  view index {
	    title 'Application - Context'
	    include *
	  }

	  view of application {
	    title 'Application - Components'
	    include *
	  }
	}
