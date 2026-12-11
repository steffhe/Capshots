package com.capshots.signin;

import android.app.Activity;
import android.os.CancellationSignal;

import androidx.credentials.Credential;
import androidx.credentials.CredentialManager;
import androidx.credentials.CredentialManagerCallback;
import androidx.credentials.CustomCredential;
import androidx.credentials.GetCredentialRequest;
import androidx.credentials.GetCredentialResponse;
import androidx.credentials.exceptions.GetCredentialCancellationException;
import androidx.credentials.exceptions.GetCredentialException;

import com.google.android.libraries.identity.googleid.GetSignInWithGoogleOption;
import com.google.android.libraries.identity.googleid.GoogleIdTokenCredential;

import java.util.concurrent.Executors;

// Sign in with Google for GoogleSignIn.cs: shows Credential Manager's Google sheet and keeps the
// result for poll(): "token:<id token>", "cancel:" or "error:<message>".
public final class GoogleSignInBridge {
    private static volatile String result = "";

    public static String poll() {
        String r = result;
        result = "";
        return r;
    }

    public static void signIn(final Activity activity, final String webClientId) {
        result = "";
        activity.runOnUiThread(new Runnable() {
            @Override
            public void run() {
                try {
                    GetSignInWithGoogleOption option = new GetSignInWithGoogleOption.Builder(webClientId).build();
                    GetCredentialRequest request = new GetCredentialRequest.Builder().addCredentialOption(option).build();
                    CredentialManager.create(activity).getCredentialAsync(activity, request, new CancellationSignal(),
                        Executors.newSingleThreadExecutor(),
                        new CredentialManagerCallback<GetCredentialResponse, GetCredentialException>() {
                            @Override
                            public void onResult(GetCredentialResponse response) {
                                Credential credential = response.getCredential();
                                if (credential instanceof CustomCredential
                                    && GoogleIdTokenCredential.TYPE_GOOGLE_ID_TOKEN_CREDENTIAL.equals(credential.getType())) {
                                    result = "token:" + GoogleIdTokenCredential.createFrom(((CustomCredential) credential).getData()).getIdToken();
                                } else {
                                    result = "error:unexpected credential " + credential.getType();
                                }
                            }

                            @Override
                            public void onError(GetCredentialException e) {
                                result = e instanceof GetCredentialCancellationException ? "cancel:" : "error:" + e.getMessage();
                            }
                        });
                } catch (Exception e) {
                    result = "error:" + e.getMessage();
                }
            }
        });
    }
}
