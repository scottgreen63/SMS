	specification {
		element system
		element container
		element component
	}

	model {
		pdxsms = system 'PDXSMS_V2' {
			application = container 'Application'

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

			infrastructure = container 'Infrastructure'
			presentation = container 'Presentation (SMS3)'
			shared = container 'Shared'

			application -> domain 'Executes use cases on domain model'
			infrastructure -> domain 'Maps and persists domain entities'
			presentation -> domain 'Uses enums/entities for UI and API contracts'
			domain -> shared 'Uses shared primitives'
		}
	}

	views {
		view index {
			title 'Domain - Context'
			include *
		}

		view of domain {
			title 'Domain - Components'
			include *
		}
	}
