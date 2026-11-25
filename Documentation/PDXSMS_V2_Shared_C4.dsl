	specification {
	  element system
	  element container
	  element component
	}

	model {
	  pdxsms = system 'PDXSMS_V2' {
	    presentation = container 'Presentation (SMS3)'
	    application = container 'Application'
	    domain = container 'Domain'
	    infrastructure = container 'Infrastructure'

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

	    presentation -> shared 'Uses shared UI/config helpers'
	    application -> shared 'Uses shared primitives and contracts'
	    domain -> shared 'Uses shared base primitives'
	    infrastructure -> shared 'Uses shared configuration/common helpers'
	  }
	}

	views {
	  view index {
	    title 'Shared - Context'
	    include *
	  }

	  view of shared {
	    title 'Shared - Components'
	    include *
	  }
	}
