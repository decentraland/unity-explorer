// Responses should always correspond to the protocol definitions at
// https://github.com/decentraland/dcl-one/blob/main/library/protocol/proto/decentraland/kernel/apis/environment_api.proto

const showDeprecated = () => console.log('JSMODULE: EnvionmentApi is DEPRECATED.');

module.exports.areUnsafeRequestAllowed = async function(messages) {
	showDeprecated();
    return { status: false }
}

module.exports.getBootstrapData = async function() {
	showDeprecated();
    return {
        baseUrl: "",
        id: "",
        useFPSThrottling: false
    }
}

module.exports.getCurrentRealm = async function() {
	showDeprecated();
    const realm = await UnityRuntime.GetRealm();
    const runtimeResponse = realm.realmInfo;
    return { currentRealm : {
            displayName : runtimeResponse.realmName,
            serverName : runtimeResponse.realmName,
            protocol: runtimeResponse.protocol,
            domain: runtimeResponse.domain,
            layer: '',
            room: ''
        }}
}

module.exports.getDecentralandTime = async function() {
	showDeprecated();
    return await UnityRuntime.GetWorldTime()
}

module.exports.getExplorerConfiguration = async function() {
	showDeprecated();
    return {
        clientUri: "",
        configurations: {}
    };
}

module.exports.getPlatform = async function() {
	showDeprecated();
    return { platform: 'desktop' };
}

module.exports.isPreviewMode = async function() {
	showDeprecated();
    return { isPreview: false };
}