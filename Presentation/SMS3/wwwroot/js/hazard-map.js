/**
 * Hazard Map JavaScript Module
 * Provides interactive mapping functionality for hazard location selection
 * Uses Leaflet.js for map rendering and interaction
 */

let map = null;
let selectedMarker = null;
let dotNetRef = null;
let pdxOverlayLayer = null;
let boundsFenceLayer = null;
let clickHandlerAttached = false;
const PDX_SMS_TILE_URL = 'https://cdn.portofportland.com/maps/sms_260702/{z}/{x}/{y}.png';
const PDX_SMS_FALLBACK_ZOOM = 16;
const PDX_SMS_NATIVE_ZOOM = 20;
const STANDARD_MAX_ZOOM = 19;

const DEFAULT_BOUNDS_CONFIG = {
    fencePoints: []
};

let mapBoundsConfig = { ...DEFAULT_BOUNDS_CONFIG };
let mapSelectionEnabled = true;

/**
 * Initialize the interactive map
 */
export function initializeMap(centerLat, centerLng, zoomLevel, dotNetReference, boundsConfig, selectionEnabled = true) {
    dotNetRef = dotNetReference;
    mapBoundsConfig = normalizeBoundsConfig(boundsConfig);
    mapSelectionEnabled = selectionEnabled !== false;
    
    try {
        // Always remove existing map if it exists to prevent conflicts
        if (map) {
            map.remove();
            map = null;
            selectedMarker = null;
            pdxOverlayLayer = null;
            boundsFenceLayer = null;
            clickHandlerAttached = false;
        }

        // Wait for DOM element to be available
        const mapContainer = document.getElementById('hazardLocationMap');
        if (!mapContainer) {
            console.error('Map container not found - retrying in 100ms');
            setTimeout(() => initializeMap(centerLat, centerLng, zoomLevel, dotNetReference, boundsConfig, selectionEnabled), 100);
            return;
        }

        // Clear any existing content in the container
        mapContainer.innerHTML = '';

        // Initialize map with specific options
        const safeZoom = Number.isFinite(zoomLevel) ? Math.min(zoomLevel, STANDARD_MAX_ZOOM) : PDX_SMS_FALLBACK_ZOOM;

        map = L.map('hazardLocationMap', {
            center: [centerLat, centerLng],
            zoom: safeZoom,
            maxZoom: STANDARD_MAX_ZOOM,
            zoomControl: true,
            doubleClickZoom: true,
            closePopupOnClick: true,
            trackResize: true
        });

        // Set cursor and interaction mode based on current state
        applyInteractionState();

        // Add OpenStreetMap tiles
        const streetMap = L.tileLayer('https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png', {
            attribution: '© <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a> contributors',
            maxZoom: 19
        });

        // Add satellite imagery
        const satellite = L.tileLayer('https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{z}/{y}/{x}', {
            attribution: 'Tiles © Esri — Source: Esri, i-cubed, USDA, USGS, AEX, GeoEye, Getmapping, Aerogrid, IGN, IGP, UPR-EGP, and the GIS User Community',
            maxZoom: 19
        });

        const pdxSmsMap = L.tileLayer(PDX_SMS_TILE_URL, {
            attribution: 'Port of Portland SMS Map',
            maxZoom: STANDARD_MAX_ZOOM,
            maxNativeZoom: PDX_SMS_NATIVE_ZOOM,
            opacity: 1
        });
        pdxOverlayLayer = pdxSmsMap;

        // Make map rendering crisper when using fallback layers at higher zoom
        if (map.getZoom() > 19) {
            map.setZoom(19);
        }

        // Companion pattern: satellite base + optional PDX overlay
        satellite.addTo(map);

        try {
            pdxSmsMap.addTo(map);
            pdxSmsMap.bringToFront();
        } catch (overlayError) {
            console.warn('Unable to add PDX SMS overlay at startup.', overlayError);
        }

        // Log if companion layer cannot load from this host/policy
        let pdxTileErrors = 0;
        pdxSmsMap.on('tileerror', () => {
            pdxTileErrors++;
            if (pdxTileErrors === 1) {
                console.warn('PDX SMS overlay unavailable from this app context. Satellite base remains active.');
            }
        });

        // Layer control
        const baseMaps = {
            "Street Map": streetMap,
            "Satellite": satellite
        };
        L.control.layers(baseMaps, undefined, {
            collapsed: false,
            position: 'topright'
        }).addTo(map);

        map.on('baselayerchange', () => {
            try {
                if (!map.hasLayer(pdxSmsMap)) {
                    pdxSmsMap.addTo(map);
                }
                pdxSmsMap.bringToFront();
                if (boundsFenceLayer) {
                    boundsFenceLayer.bringToFront();
                }
            } catch (overlayError) {
                console.warn('Unable to enforce required PDX SMS overlay.', overlayError);
            }
        });

        drawBoundsFence();

        // Ensure map interaction state is consistently applied after init
        applyInteractionState();

        console.log('Map initialized successfully');

    } catch (error) {
        console.error('Error initializing map:', error);
    }
}

function drawBoundsFence() {
    if (!map || !Array.isArray(mapBoundsConfig.fencePoints) || mapBoundsConfig.fencePoints.length < 3) {
        return;
    }

    const latLngPoints = mapBoundsConfig.fencePoints.map(point => [point.latitude, point.longitude]);

    boundsFenceLayer = L.polygon(latLngPoints, {
        color: '#ff0000',
        weight: 2,
        opacity: 0.9,
        fillColor: '#ff0000',
        fillOpacity: 0.08,
        dashArray: '6,4'
    }).addTo(map);

    boundsFenceLayer.bringToFront();
}

/**
 * Handle map click events
 */
function onMapClick(e) {
    if (!mapSelectionEnabled) {
        return;
    }

    const lat = e.latlng.lat;
    const lng = e.latlng.lng;
    
    console.log('Map clicked at:', lat, lng);
    
    // Description is intentionally blank and required for user entry
    setMapLocation(lat, lng, '');
}

function setMapCursor() {
    const mapContainer = document.getElementById('hazardLocationMap');
    if (!mapContainer) {
        return;
    }

    mapContainer.style.cursor = mapSelectionEnabled ? 'crosshair' : 'default';
}

function applyInteractionState() {
    if (!map) {
        return;
    }

    setMapCursor();

    if (mapSelectionEnabled) {
        if (!clickHandlerAttached) {
            map.on('click', onMapClick);
            clickHandlerAttached = true;
        }
    } else if (clickHandlerAttached) {
        map.off('click', onMapClick);
        clickHandlerAttached = false;
    }
}

export function setMapInteractionEnabled(enabled) {
    mapSelectionEnabled = Boolean(enabled);
    applyInteractionState();
}

/**
 * Set map location with marker and notify Blazor
 */
function setMapLocation(lat, lng, description) {
    if (!map) {
        return;
    }

    const effectiveDescription = description ?? '';

    // Remove existing marker
    if (selectedMarker && map) {
        map.removeLayer(selectedMarker);
    }
    
    // Create custom red marker
    const selectedIcon = L.divIcon({
        html: `<div style="background-color: #dc3545; border: 3px solid #fff; border-radius: 50%; width: 24px; height: 24px; box-shadow: 0 3px 6px rgba(0,0,0,0.4); position: relative;">
                 <div style="position: absolute; bottom: -8px; left: 50%; transform: translateX(-50%); width: 0; height: 0; border-left: 6px solid transparent; border-right: 6px solid transparent; border-top: 8px solid #dc3545;"></div>
               </div>`,
        iconSize: [24, 32],
        iconAnchor: [12, 32],
        popupAnchor: [0, -32],
        className: 'custom-red-marker'
    });
    
    // Add new marker
    selectedMarker = L.marker([lat, lng], {icon: selectedIcon})
        .addTo(map)
        .bindPopup(`<strong>Selected Location</strong><br><small>Coordinates: ${lat.toFixed(6)}, ${lng.toFixed(6)}</small>`)
        .openPopup();
    
    // Notify Blazor component
    if (dotNetRef) {
        try {
            dotNetRef.invokeMethodAsync('OnMapLocationSelected', lat, lng, effectiveDescription);
        } catch (error) {
            console.error('Error calling Blazor method:', error);
        }
    }
    
    console.log('Location set:', lat, lng, effectiveDescription);
}

function normalizeBoundsConfig(boundsConfig) {
    if (!boundsConfig || typeof boundsConfig !== 'object') {
        return { ...DEFAULT_BOUNDS_CONFIG };
    }

    const inputFencePoints = Array.isArray(boundsConfig.fencePoints) ? boundsConfig.fencePoints : [];
    const fencePoints = inputFencePoints
        .map(point => {
            if (!point || typeof point !== 'object') {
                return null;
            }

            const latitudeValue = point.latitude ?? point.Latitude;
            const longitudeValue = point.longitude ?? point.Longitude;

            const latitude = Number(latitudeValue);
            const longitude = Number(longitudeValue);

            if (!Number.isFinite(latitude) || !Number.isFinite(longitude)) {
                return null;
            }

            return { latitude, longitude };
        })
        .filter(point => point !== null);

    return {
        fencePoints
    };
}

/**
 * Reverse geocoding to get human-readable address
 */
async function reverseGeocode(lat, lng) {
    try {
        const response = await fetch(`https://nominatim.openstreetmap.org/reverse?lat=${lat}&lon=${lng}&format=json&addressdetails=1`);
        const data = await response.json();
        return data.display_name || `Location: ${lat.toFixed(6)}, ${lng.toFixed(6)}`;
    } catch (error) {
        throw new Error('Geocoding failed');
    }
}

/**
 * Get current GPS location
 */
export function getCurrentLocation() {
    if (!navigator.geolocation) {
        alert('Geolocation is not supported by this browser.');
        return;
    }
    
    navigator.geolocation.getCurrentPosition(
        (position) => {
            const lat = position.coords.latitude;
            const lng = position.coords.longitude;
            
            // Set map view and location without restricting the selected coordinates to the fence.
            if (map) {
                map.setView([lat, lng], 17);
            }

            reverseGeocode(lat, lng)
                .then(description => {
                    setMapLocation(lat, lng, `Current location: ${description}`);
                })
                .catch(() => {
                    setMapLocation(lat, lng, `Current location: ${lat.toFixed(6)}, ${lng.toFixed(6)}`);
                });
        },
        (error) => {
            console.error('Geolocation error:', error);
            alert('Unable to retrieve your location. Please check your device settings and try again.');
        },
        {
            enableHighAccuracy: true,
            timeout: 10000,
            maximumAge: 60000
        }
    );
}

/**
 * Clear map selection
 */
export function clearSelection() {
    if (selectedMarker && map) {
        map.removeLayer(selectedMarker);
        selectedMarker = null;
    }
    console.log('Map selection cleared');
}

/**
 * Set map location from coordinates (for existing locations)
 */
export function setLocationFromCoordinates(lat, lng, description) {
    if (map) {
        map.setView([lat, lng], 16);
        setMapLocation(lat, lng, description || 'Existing location');
    }
}

/**
 * Clean up map resources
 */
export function destroyMap() {
    if (map) {
        map.remove();
        map = null;
        selectedMarker = null;
    }
    clickHandlerAttached = false;
    mapSelectionEnabled = true;
    dotNetRef = null;
    console.log('Map destroyed');
}