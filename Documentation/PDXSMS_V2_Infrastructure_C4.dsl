	specification {
	  element system
	  element container
	  element component
	  element external_system
	}

	model {
	  sql_database = external_system 'SMS SQL Database' {
	    description 'Primary relational data store.'
	  }

	  hazard_storage = external_system 'Hazard EFile Cloud Storage' {
	    description 'Cloud storage for hazard files.'
	  }

	  pdxsms = system 'PDXSMS_V2' {
	    presentation = container 'Presentation (SMS3)'

		application = container 'Application' {
		  application_services = component 'Application Services' {
			description 'Use-case orchestration services that call infrastructure abstractions via DI.'
		  }
		}

	    infrastructure = container 'Infrastructure' {
	      description 'Persistence and external integration implementations.'

		  infrastructure_interfaces = component 'Infrastructure Interfaces' {
			description 'Infrastructure-facing contracts resolved from Application services (repositories, storage, messaging, security abstractions).'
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
			description 'Procedure names, parameter names, and field-name contract constants used by persistence layer.'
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
	    }

	    domain = container 'Domain'
	    shared = container 'Shared'

	    application -> infrastructure 'Uses repositories and integration implementations'
	    presentation -> infrastructure 'Uses UI-facing infrastructure services'
	    infrastructure -> domain 'Maps and persists domain entities'
	    infrastructure -> shared 'Uses shared primitives/configuration'
	  }
	}

	views {
	  view index {
	    title 'Infrastructure - Context'
	    include *
	  }

	  view of infrastructure {
	    title 'Infrastructure - Components'
	    include *
	  }
	}
